# Cross-platform server monitoring with source-side telemetry reduction

A monitoring system made of an agent installed on each server and a central web application: a controller with a web UI and enrolled agents. The agent collects CPU, memory, disk, and network metrics on
Linux and Windows once per second, **reduces the telemetry on the server itself before sending it**, and the backend
stores it in PostgreSQL with TimescaleDB and shows it in a web UI.

## The research behind it

This project is the practical part of a coursework on telemetry reduction.

- **Object of research:** the process of collecting and storing the telemetry of server hosts.
- **Subject of research:** methods that reduce the volume of telemetry before it is transmitted.
- **Goal:** show with measured numbers that the agent sends X % fewer bytes while the chart the server redraws never differs from the real signal by more than specified Y error.

**The claim to prove.** Sending every metric once per second as raw binary costs 16 bytes per point, about 7.2 MB
per server per day. The agent cuts that in two steps:
1. **A lossy filter** (Swing or Deadband) sends only the points needed to redraw the signal within an error bound
   epsilon, for example 1 % of the metric's range.
2. **A lossless codec** (Gorilla) writes those points in very few bits.

The backend redraws one point per second from what it receives, and every redrawn point is guaranteed to be within
epsilon of the measured one. A reduction figure is only meaningful next to its error, so every result reports both.

**Results so far** (Swing + Gorilla, epsilon 1 % of the range, one batch every 30 s, one server):

| Source | Profile | Raw binary | With the pipeline | Traffic saved | Largest error |
|---|---|---|---|---|---|
| Dataset, 30 days | idle | 7.17 MB/day | 0.86 MB/day | 88.0 % | 1 % of the range |
| Dataset, 30 days | load | 7.17 MB/day | 1.85 MB/day | 74.3 % | 1 % of the range |
| Live Linux, 24 hours | idle | 7.21 MB/day | 1.74 MB/day | 75.9 % | 1 % of the range |
| Live Linux, 24 hours | load | 7.21 MB/day | 0.99 MB/day | 86.3 % | 1 % of the range |
| Live Windows, 24 hours | idle | 7.21 MB/day | 0.72 MB/day | 90.0 % | 1 % of the range |
| Live Windows, 24 hours | load | 7.21 MB/day | 0.90 MB/day | 87.5 % | 1 % of the range |

The live rows come from a day-long run on real GitHub-hosted Linux and Windows servers. Measured directly between a
raw and a swing agent on the same server, the swing agent sent 88 to 93 % fewer bytes. All tables, per metric and
per configuration, are in [`Result_Log.md`](Result_Log.md).

## Documentation

| Document | What it covers |
|---|---|
| [`ARCHITECTURE.md`](ARCHITECTURE.md) | The parts of the system, agent authentication, endpoints, data flows, the database, configuration |
| [`TELEMETRY_PIPELINE.md`](TELEMETRY_PIPELINE.md) | How the agent reduces its traffic: sampling, filters, anchors, Gorilla, the batch format, and how the backend redraws the signal |
| [`analytics/README.md`](analytics/README.md) | The traffic analysis: what it measures and how to run it on the dataset |
| [`.github/workflows/README.md`](.github/workflows/README.md) | The CI workflows and how to run the day-long live test on real Linux and Windows servers |
| [`Result_Log.md`](Result_Log.md) | The measured results |

## Repository layout

| Path | What it is |
|---|---|
| `src/Monitoring.Agent` | The agent: a .NET 10 Worker Service for Linux and Windows |
| `src/Monitoring.Backend` | The backend: an ASP.NET Core Minimal API that also serves the web UI |
| `src/Monitoring.Shared` | Code both sides share: the batch format, Gorilla, the filters, the reconstruction |
| `src/Monitoring.Web` | The web UI: React, TypeScript, MUI |
| `tests/Monitoring.Tests.Unit` | xUnit tests |
| `tests/e2e`, `docker/` | Scripts and images for the end-to-end and live tests |
| `analytics/` | The traffic analysis, outside the application |

## Getting started

### What you need

| Tool | Needed for |
|---|---|
| Docker (Docker Desktop on Windows) | the database, the server image, the Ubuntu agent container, backend tests |
| .NET 10 SDK | building and running the backend and the agent locally |
| Node.js 24 | running the web UI locally |
| Python 3.12 or newer | the traffic analysis only (`analytics/`) |

### 1. Configure the database credentials

PowerShell:

```powershell
Copy-Item .env.example .env
```

bash:

```bash
cp .env.example .env
```

Edit `.env` and set `POSTGRES_DB`, `POSTGRES_USER`, and `POSTGRES_PASSWORD`. Keep `ASPNETCORE_ENVIRONMENT=Development`:
until user sign-in is built, the host and metric endpoints, and with them the web UI, exist only in Development.
The `COMPOSE_FILE` line makes plain `docker compose` also publish the database on `127.0.0.1:5432`.

### 2. Start the server

**Option A: everything in Docker.** The image builds the web UI into the backend, so one container serves both.

```powershell
docker compose up --build -d
```

- Web UI and API: http://localhost:8080
- The backend applies the database migrations at startup.
- Stop with `docker compose down`; add `-v` to delete the data as well.

**Option B: backend and web UI on your machine, database in Docker.** Use this while changing the code.

1. Start only the database:

   ```powershell
   docker compose up -d db
   ```

2. Give the backend its connection string (once). It is kept in user secrets, never in a settings file. Use the
   values from your `.env`:

   ```powershell
   dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Database=<POSTGRES_DB>;Username=<POSTGRES_USER>;Password=<POSTGRES_PASSWORD>" --project src/Monitoring.Backend
   ```

3. Run the backend in Development:

   ```powershell
   dotnet run --project src/Monitoring.Backend --launch-profile http
   ```

   It listens on http://localhost:5103; Swagger UI is at http://localhost:5103/swagger.

4. In a second terminal, run the web UI. Its dev server forwards `/api` to the backend:

   PowerShell:

   ```powershell
   cd src/Monitoring.Web
   npm ci
   $env:VITE_BACKEND_URL = "http://localhost:5103"
   npm run dev
   ```

   bash:

   ```bash
   cd src/Monitoring.Web
   npm ci
   export VITE_BACKEND_URL=http://localhost:5103
   npm run dev
   ```

   Open http://localhost:5173.

### 3. Create a host and get an enrollment code

Every agent belongs to a host record, and a host is enrolled with a one-time code valid for 30 minutes.

- **In the web UI:** open the host list, choose **Create host**, enter a name, and copy the code. It is shown only
  once.
- **Or through the API** (use port 5103 for option B):

  PowerShell:

  ```powershell
  Invoke-RestMethod -Method Post http://localhost:8080/api/hosts -ContentType 'application/json' -Body '{"displayName":"web-01"}'
  ```

  bash:

  ```bash
  curl -X POST http://localhost:8080/api/hosts -H 'Content-Type: application/json' -d '{"displayName":"web-01"}'
  ```

  The `enrollmentCode` field of the answer is the code.

A lost or expired code is replaced from the host's page or with `POST /api/hosts/{id}/enrollment-codes`.

### 4. Install and enroll an agent

The agent has two commands: `enroll --server <URL> --code <CODE>` exchanges the code for the agent's own token, and
`run` starts sampling and sending. The token is stored in the agent's state directory: a file with mode 0600 on
Linux, protected with DPAPI on Windows. It never appears in logs. Settings such as the filter, the error bounds, and
the flush interval are described in `ARCHITECTURE.md` section 6.

**Option A: on your development machine.** Choose a state directory you can write to; the default
(`/var/lib/monitoring-agent` or `%ProgramData%\MonitoringAgent`) needs administrator rights.

PowerShell:

```powershell
$env:Agent__StateDirectory = "$PWD\.agent-state"
dotnet run --project src/Monitoring.Agent -- enroll --server http://localhost:8080 --code <CODE>
dotnet run --project src/Monitoring.Agent -- run
```

bash:

```bash
export Agent__StateDirectory="$PWD/.agent-state"
dotnet run --project src/Monitoring.Agent -- enroll --server http://localhost:8080 --code <CODE>
dotnet run --project src/Monitoring.Agent -- run
```

Stop it with Ctrl+C; it sends its last batch before it exits. On Windows, if the network or CPU counters are
missing, the machine's performance counters are damaged; `lodctr /R` in an administrator terminal repairs them.

**Option B: the ready Ubuntu agent container.** The test stack starts its own database, a backend in Development,
and an Ubuntu 24.04 agent that creates its host and enrolls itself on the first start:

```powershell
docker compose -f docker-compose.yml -f docker-compose.test.yml up --build -d
```

- Backend and web UI: http://localhost:5103. The agent shows up as host `test-ubuntu`.
- It uses its own project (`monitoring-test`) and volumes, so it does not touch the data of the main stack.
- Stop with `docker compose -f docker-compose.yml -f docker-compose.test.yml down`; add `-v` to delete its data.

Inside a container, CPU and memory describe the Docker virtual machine, the network covers only the container's own
interface, and the disk is the container's file system. Use a real host for real numbers.

**Option C: a remote server, by copying the published agent.**

First make the backend reachable from that server. Compose publishes it only on `127.0.0.1:8080`; change the
`ports` entry of the `backend` service in `docker-compose.yml` (for example to `"8080:8080"`), or put a reverse
proxy in front of it. Use TLS for anything beyond a test network, because the agent token is a credential.

1. Publish a self-contained agent on your machine. It needs no .NET on the target:

   ```powershell
   dotnet publish src/Monitoring.Agent -c Release -r linux-x64 --self-contained -o out/agent-linux
   ```

   For Windows servers use `-r win-x64 -o out/agent-windows`.

2. Copy the whole output directory to the server, for example:

   ```powershell
   scp -r out/agent-linux user@server:/tmp/monitoring-agent
   ```

3. **On a Linux server**, install it under a dedicated user and enroll it:

   ```bash
   sudo mv /tmp/monitoring-agent /opt/monitoring-agent
   sudo useradd --system --home-dir /var/lib/monitoring-agent --shell /usr/sbin/nologin monitoring
   sudo install -d -m 700 -o monitoring /var/lib/monitoring-agent
   sudo -u monitoring /opt/monitoring-agent/Monitoring.Agent enroll --server http://<backend-host>:8080 --code <CODE>
   ```

   Then run it as a systemd service. Create `/etc/systemd/system/monitoring-agent.service`:

   ```ini
   [Unit]
   Description=Monitoring agent
   After=network-online.target
   Wants=network-online.target

   [Service]
   Type=notify
   User=monitoring
   ExecStart=/opt/monitoring-agent/Monitoring.Agent run
   Restart=on-failure

   [Install]
   WantedBy=multi-user.target
   ```

   ```bash
   sudo systemctl daemon-reload
   sudo systemctl enable --now monitoring-agent
   journalctl -u monitoring-agent -f
   ```

4. **On a Windows server**, copy `out/agent-windows` to `C:\monitoring-agent` and, in an administrator PowerShell,
   enroll it and register it as a Windows Service:

   ```powershell
   C:\monitoring-agent\Monitoring.Agent.exe enroll --server http://<backend-host>:8080 --code <CODE>
   New-Service -Name MonitoringAgent -BinaryPathName '"C:\monitoring-agent\Monitoring.Agent.exe" run' -StartupType Automatic
   Start-Service MonitoringAgent
   ```

   The token is stored in `%ProgramData%\MonitoringAgent`, protected with DPAPI for the machine, so the service
   account can read it. The service writes its log to the Windows Application event log.

Within a minute the host turns `Online` in the web UI and its charts start to fill. If the agent stops, the host
turns `Offline` after 120 s.

### 5. Run the tests

```powershell
dotnet test tests/Monitoring.Tests.Unit
```

The backend tests start a TimescaleDB container, so Docker must be running.

```powershell
cd src/Monitoring.Web
npm test
```

```powershell
python -m unittest discover -s analytics/tests
```

The traffic analysis itself, on the dataset and on real servers, is described in `analytics/README.md` and
`.github/workflows/README.md`.
