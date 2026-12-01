# One segment of the live run on a Windows runner (decision A41).
#
# Expects PostgreSQL 17 with TimescaleDB and the database "monitoring" (see the live workflow), and a
# Release build. Starts the backend natively, enrolls two agents on this host (raw = baseline level 2,
# swing = the proposed pipeline) and runs them as Windows services, runs tests/e2e/load_profile.py for
# MINUTES as the timer, stops the services gracefully, and exports what the backend stored for each agent
# plus the agent's own 1 Hz trace.
# Everything runs in one step because the runner ends the processes of a step when the step finishes.
#
# Environment: SEGMENT, PROFILE (idle or load), MINUTES, OUT_DIR, PGUSER, PGPASSWORD, PGBIN, and
# optionally SEED, FLUSH, EPS_CPU, EPS_MEM, EPS_DISK, EPS_NET, DOWNLOAD_URL, UPLOAD_URL.
$ErrorActionPreference = 'Stop'

function Get-Setting([string]$name, [string]$default) {
    $value = [Environment]::GetEnvironmentVariable($name)
    if ([string]::IsNullOrWhiteSpace($value)) { return $default }
    return $value
}

$segment = [int](Get-Setting 'SEGMENT' '')
$profileName = Get-Setting 'PROFILE' ''
$minutes = [double](Get-Setting 'MINUTES' '')
$out = Get-Setting 'OUT_DIR' ''
$seed = [int](Get-Setting 'SEED' '42')
$flush = Get-Setting 'FLUSH' '30'
$backendUrl = 'http://127.0.0.1:5103'
$work = Join-Path $env:RUNNER_TEMP 'live'
New-Item -ItemType Directory -Force $out, $work | Out-Null

$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ASPNETCORE_URLS = $backendUrl
$env:ConnectionStrings__Default = "Host=127.0.0.1;Database=monitoring;Username=$env:PGUSER;Password=$env:PGPASSWORD"
$bin = Resolve-Path src/Monitoring.Backend/bin/Release/net10.0
$backend = Start-Process dotnet -ArgumentList "$bin\Monitoring.Backend.dll" -WorkingDirectory $bin -PassThru `
    -RedirectStandardOutput "$out/backend.log" -RedirectStandardError "$out/backend.err.log"
$ready = $false
for ($i = 0; $i -lt 90 -and -not $ready; $i++) {
    try {
        $ready = (Invoke-WebRequest -Method Post "$backendUrl/api/agent/batches" -SkipHttpErrorCheck).StatusCode -eq 401
    } catch { }
    if (-not $ready) { Start-Sleep 2 }
}
if (-not $ready) { throw 'The backend did not start.' }
Remove-Item Env:ConnectionStrings__Default

$agent = Resolve-Path src/Monitoring.Agent/bin/Release/net10.0/Monitoring.Agent.exe
$agentsStarted = Get-Date

# The agents run as Windows services, so Stop-Service ends them like SIGTERM on Linux: each agent closes its open
# segments, seals the final batch, and drains the outbox. A service has no console, so its log goes to the
# Application event log, which Save-AgentEvents copies next to the other logs.
function Get-ServiceName([string]$variant) { "MonitoringAgent-live-$variant" }

function Save-AgentEvents {
    try {
        Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $agentsStarted } -ErrorAction Stop |
            Where-Object { $_.ProviderName -like '*Monitoring*' -or $_.ProviderName -eq '.NET Runtime' } |
            Format-List TimeCreated, ProviderName, LevelDisplayName, Message | Out-File "$out/agent-events.log" -Encoding utf8
    } catch {
        'No agent events in the Application log.' | Out-File "$out/agent-events.log" -Encoding utf8
    }
}

foreach ($variant in 'raw', 'swing') {
    $state = Join-Path $work "agent-$variant"
    $hostName = "live-windows-s$segment-$variant"
    $env:Agent__StateDirectory = $state
    $code = (Invoke-RestMethod -Method Post "$backendUrl/api/hosts" -ContentType 'application/json' `
        -Body (@{ displayName = $hostName } | ConvertTo-Json)).enrollmentCode
    Write-Host "::add-mask::$code"
    & $agent enroll --server $backendUrl --code $code
    if ($LASTEXITCODE -ne 0) { throw "Enrollment of $hostName failed." }
    Remove-Variable code

    # The credential is protected with DPAPI in machine scope, so the service account can read it.
    $settings = @(
        "--Agent:StateDirectory=$state",
        "--Agent:TraceDirectory=$(Join-Path $state 'traces')",
        "--Agent:Filter=$variant",
        "--Agent:FlushSeconds=$flush",
        '--Agent:Outbox=memory',
        "--Agent:Epsilon:Cpu=$(Get-Setting 'EPS_CPU' '1')",
        "--Agent:Epsilon:Mem=$(Get-Setting 'EPS_MEM' '1')",
        "--Agent:Epsilon:Disk=$(Get-Setting 'EPS_DISK' '1')",
        "--Agent:Epsilon:Net=$(Get-Setting 'EPS_NET' '50000')"
    ) -join ' '
    $name = Get-ServiceName $variant
    New-Service -Name $name -BinaryPathName "`"$agent`" run $settings" -StartupType Manual | Out-Null
    try {
        Start-Service -Name $name
    } catch {
        Save-AgentEvents
        throw
    }
}
Remove-Item Env:Agent__StateDirectory

$load = @('tests/e2e/load_profile.py', '--profile', $profileName, '--minutes', $minutes, '--seed', ($seed + $segment),
    '--activities', "$out/activities.csv")
if ($env:DOWNLOAD_URL) { $load += @('--download-url', $env:DOWNLOAD_URL) }
if ($env:UPLOAD_URL) { $load += @('--upload-url', $env:UPLOAD_URL) }
python @load 2>&1 | Tee-Object -FilePath "$out/load.log"

# Stop-Service waits until each agent has sent its final batch (the agent gives the outbox up to 5 s).
foreach ($variant in 'raw', 'swing') {
    $name = Get-ServiceName $variant
    Stop-Service -Name $name
    & sc.exe delete $name | Out-Null
}
Save-AgentEvents
Stop-Process -Id $backend.Id

$status = 0
foreach ($variant in 'raw', 'swing') {
    $hostName = "live-windows-s$segment-$variant"
    $trace = Get-ChildItem (Join-Path $work "agent-$variant/traces/*.csv") | Sort-Object LastWriteTime | Select-Object -Last 1
    Copy-Item $trace "$out/$variant-trace.csv"
    foreach ($query in 'agent_samples', 'agent_epsilons', 'live_batches', 'live_batch_series') {
        $name = $query -replace '^(agent|live)_', ''
        & "$env:PGBIN\psql" -h 127.0.0.1 -d monitoring --csv -v "host=$hostName" -f "tests/e2e/$query.sql" -o "$out/$variant-$name.csv"
        if ($LASTEXITCODE -ne 0) { throw "Export $query for $hostName failed." }
    }
    python tests/e2e/compare_agent_trace.py "$out/$variant-trace.csv" "$out/$variant-samples.csv" "$out/$variant-epsilons.csv" `
        --min-covered ([int]($minutes * 30)) 2>&1 | Tee-Object -FilePath "$out/$variant-compare.txt"
    if ($LASTEXITCODE -ne 0) { $status = 1 }
}

if (Select-String -Path "$out/*.log" -Pattern 'mst_' -Quiet) { Write-Host 'An agent token appears in the logs.'; $status = 1 }
"os,segment,profile,minutes,flush`nwindows,$segment,$profileName,$minutes,$flush" | Set-Content "$out/segment.csv" -Encoding utf8NoBOM
exit $status
