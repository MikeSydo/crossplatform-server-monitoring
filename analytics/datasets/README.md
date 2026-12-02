# Datasets

Original 1 Hz traces of the traffic analysis. Each one goes through the agent pipeline offline
(`Monitoring.Agent replay`). The two parts differ in where the data lives.

## Mock traces: `mock-<profile>-seed<seed>/`

These are deterministic traces of 30 days (2 592 000 s) for one host with five series, written by
`analytics/replay_sweep.py` (decision A40). There are three load profiles:

| Profile | What it models |
|---|---|
| `idle` | A host at rest. CPU is 1 to 6 % with rare short background tasks. Memory is almost flat, disk grows rarely, and the network carries only background traffic of a few hundred bytes per second plus keep-alive bursts. |
| `load` | A host under load. CPU runs busy periods of 2 to 15 minutes at 40 to 100 %. Memory grows and is released. Disk write periods alternate with cleanups. The network carries transfers of 1 to 50 MB/s. |
| `mixed` | The original mock trace: plateaus, spikes, drift, and bursts. It is unchanged, so earlier results stay reproducible. |

Every directory holds `manifest.json`, which is committed, and the trace CSV, which git ignores.
- **Size:** a trace is about 13 million lines and about 300 MB, so it is published separately for the
  examination committee.
- **Contents of `manifest.json`:** generator, profile, seed, start, duration, number of points, size, and SHA-256.
- **Reproducing a trace:** run the command recorded in `manifest.json`, or
  `python analytics/replay_sweep.py --profiles <profile>`. Either gives a byte-identical file. `replay_sweep.py`
  refuses to continue if a regenerated trace no longer matches its committed checksum.

## Live: `live/<os>-<variant>/seg<N>-<profile>.csv.gz`

These are traces recorded by the real agents of the day-long live run (`.github/workflows/live.yml`, decision A41):
- **Agents:** a raw agent and a swing agent ran side by side on each GitHub-hosted runner, one Linux and one Windows.
- **Segments:** each segment is one job of about 5 hours, with the profile `idle` or `load`.
- **Source:** `analytics/live_report.py` copies the traces here from the artifacts, under `<out>/datasets/live`.
- **Storage:** the files are small (about 2 MB each, gzip), so they are committed.

## Format

All traces share one format: `metric,timestamp,value`.
- `metric`: 1 `cpu.usage`, 2 `mem.used`, 3 `disk.used`, 4 `net.rx`, 5 `net.tx`.
- `timestamp`: whole Unix seconds.
- `value`: the sample in its metric unit, in shortest round-trip form. CPU, memory, and disk are in percent,
  network in bytes per second.

Gaps (missed seconds) are part of the signal.
