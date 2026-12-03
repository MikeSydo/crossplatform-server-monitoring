# Result log

Measured results of the traffic analysis: how many bytes the agent sends with the reduction pipeline, next to the
error of the chart the backend redraws. How to reproduce every table is in `analytics/README.md`; how the
pipeline works is in `TELEMETRY_PIPELINE.md`.

## How to read the tables

- **X** is the traffic reduction against raw binary transmission (16 bytes per point, the baseline):
  `X = (1 - bytes / raw bytes) * 100 %`. Bytes are HTTP request bodies; HTTP headers and TLS are not counted.
  - *X streams only*: the Gorilla streams alone (codec efficiency).
  - *X full body*: the metric's share of the whole HTTP body, with each batch header split over its sections.
- **Y_max** is the largest difference between a measured point and the point the backend redraws, in the
  metric's unit. **Y_norm** is Y_max as a percent of the metric's range in the trace. The guarantee is
  Y_max <= epsilon for every point.
- **Epsilon** is 1 % of the range of each metric in the trace (the reference configuration), flush interval 30 s.
- **Filters:** `swing` and `deadband` are always followed by Gorilla (the proposed pipeline). `gorilla` is the
  lossless codec alone (error 0). "all 5 series" rows give the whole HTTP body of one host.
- **Hypothesis** (expected X): 50 to 80 % for smooth metrics (memory, disk), 30 to 50 % for fluctuating ones
  (CPU, network). "hypothesis above" means the measured X is higher than expected.

## Summary: Swing + Gorilla, epsilon 1 % of the range, flush 30 s, one host

| Source | Profile | Raw bytes per day | Pipeline bytes per day | X | Largest Y_norm (at epsilon 1 % of the range) |
|---|---|---|---|---|---|
| Dataset (30 days) | idle | 7.171 MB | 0.858 MB | 88.0 % | 1.0 % |
| Dataset (30 days) | load | 7.171 MB | 1.846 MB | 74.3 % | 1.0 % |
| Dataset (30 days) | mixed | 7.171 MB | 0.993 MB | 86.2 % | 1.0 % |
| Live Linux (day-long run) | idle | 7.206 MB | 1.739 MB | 75.9 % | 1.0 % |
| Live Linux (day-long run) | load | 7.206 MB | 0.988 MB | 86.3 % | 1.0 % |
| Live Windows (day-long run) | idle | 7.206 MB | 0.718 MB | 90.0 % | 1.0 % |
| Live Windows (day-long run) | load | 7.206 MB | 0.901 MB | 87.5 % | 1.0 % |

The live rows replay the recorded traces of the day-long run (about 24.2 hours per server: 14.5 h idle and 9.7 h
load). What the two agents really sent, with the agents' own epsilons:

| Server | Profile | Raw agent bytes per day | Swing agent bytes per day | X measured |
|---|---|---|---|---|
| Linux | idle | 7.206 MB | 0.536 MB | 92.6 % |
| Linux | load | 7.206 MB | 0.593 MB | 91.8 % |
| Windows | idle | 7.206 MB | 0.649 MB | 91.0 % |
| Windows | load | 7.206 MB | 0.843 MB | 88.3 % |

## Dataset

Deterministic mock traces of 30 days at 1 Hz (seed 42), replayed offline through every configuration with the
agent's and the backend's own code. One day of the load profile was also fed through the real backend: the stored
bytes matched the replay exactly.

| Date | Analysis | Trace | Metric | Filter | Epsilon | X streams only | X full body | Y_max | Y_norm | Notes |
|---|---|---|---|---|---|---|---|---|---|---|
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | cpu.usage | swing | 0.1445 (1% of range) | 62.2 % | 58.7 % | 0.1445 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | cpu.usage | deadband | 0.1445 (1% of range) | 58.2 % | 54.9 % | 0.1445 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | cpu.usage | gorilla | 0 | 50.2 % | 48.2 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | mem.used | swing | 0.06797 (1% of range) | 98.2 % | 95.7 % | 0.06796 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | mem.used | deadband | 0.06797 (1% of range) | 98.2 % | 95.6 % | 0.0679 | 0.999 % | max Y_max/epsilon 0.999 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | mem.used | gorilla | 0 | 59.5 % | 57.1 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | disk.used | swing | 0.0365 (1% of range) | 98.3 % | 95.8 % | 0.0122 | 0.334 % | max Y_max/epsilon 0.334, hypothesis above |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | disk.used | deadband | 0.0365 (1% of range) | 98.3 % | 95.8 % | 0.03 | 0.822 % | max Y_max/epsilon 0.822 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | disk.used | gorilla | 0 | 94.8 % | 90.9 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | net.rx | swing | 785.3 (1% of range) | 97.6 % | 95.0 % | 785.1 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | net.rx | deadband | 785.3 (1% of range) | 97.7 % | 95.1 % | 785 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | net.rx | gorilla | 0 | 51.2 % | 49.1 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | net.tx | swing | 785.3 (1% of range) | 97.6 % | 95.0 % | 785.2 | 0.946 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | net.tx | deadband | 785.3 (1% of range) | 97.7 % | 95.1 % | 785.1 | 0.945 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | net.tx | gorilla | 0 | 51.2 % | 49.1 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | all 5 series | swing | as above | n/a | 88.0 % | per metric | per metric | 0.858 MB/day against 7.171 MB/day raw |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | all 5 series | deadband | as above | n/a | 87.3 % | per metric | per metric | 0.910 MB/day against 7.171 MB/day raw |
| 2026-12-02 | dataset | mock idle, seed 42, flush 30 s | all 5 series | gorilla | as above | n/a | 58.9 % | per metric | per metric | 2.950 MB/day against 7.171 MB/day raw |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | cpu.usage | swing | 1 (1% of range) | 60.5 % | 57.6 % | 1 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | cpu.usage | deadband | 1 (1% of range) | 58.2 % | 55.6 % | 1 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | cpu.usage | gorilla | 0 | 54.3 % | 52.1 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | mem.used | swing | 0.5532 (1% of range) | 98.2 % | 95.9 % | 0.5413 | 0.978 % | max Y_max/epsilon 0.978, hypothesis above |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | mem.used | deadband | 0.5532 (1% of range) | 96.3 % | 92.7 % | 0.5532 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | mem.used | gorilla | 0 | 57.3 % | 54.9 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | disk.used | swing | 0.3 (1% of range) | 98.2 % | 96.0 % | 0.04751 | 0.158 % | max Y_max/epsilon 0.158, hypothesis above |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | disk.used | deadband | 0.3 (1% of range) | 98.1 % | 95.9 % | 0.3 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | disk.used | gorilla | 0 | 91.0 % | 87.3 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | net.rx | swing | 7.788e+05 (1% of range) | 63.8 % | 60.8 % | 7.788e+05 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | net.rx | deadband | 7.788e+05 (1% of range) | 61.3 % | 58.7 % | 7.788e+05 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | net.rx | gorilla | 0 | 52.6 % | 50.4 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | net.tx | swing | 7.788e+05 (1% of range) | 63.8 % | 60.8 % | 7.788e+05 | 0.999 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | net.tx | deadband | 7.788e+05 (1% of range) | 61.3 % | 58.7 % | 7.788e+05 | 0.999 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | net.tx | gorilla | 0 | 52.5 % | 50.4 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | all 5 series | swing | as above | n/a | 74.3 % | per metric | per metric | 1.846 MB/day against 7.171 MB/day raw |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | all 5 series | deadband | as above | n/a | 72.3 % | per metric | per metric | 1.985 MB/day against 7.171 MB/day raw |
| 2026-12-02 | dataset | mock load, seed 42, flush 30 s | all 5 series | gorilla | as above | n/a | 59.0 % | per metric | per metric | 2.940 MB/day against 7.171 MB/day raw |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | cpu.usage | swing | 0.9381 (1% of range) | 67.0 % | 63.5 % | 0.9381 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | cpu.usage | deadband | 0.9381 (1% of range) | 63.0 % | 59.7 % | 0.938 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | cpu.usage | gorilla | 0 | 53.6 % | 51.4 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | mem.used | swing | 0.3551 (1% of range) | 98.1 % | 95.6 % | 0.3551 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | mem.used | deadband | 0.3551 (1% of range) | 98.0 % | 95.4 % | 0.3551 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | mem.used | gorilla | 0 | 56.0 % | 53.7 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | disk.used | swing | 0.37 (1% of range) | 98.3 % | 95.9 % | 0.3698 | 0.999 % | max Y_max/epsilon 0.999, hypothesis above |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | disk.used | deadband | 0.37 (1% of range) | 98.3 % | 95.9 % | 0.37 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | disk.used | gorilla | 0 | 94.8 % | 90.9 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | net.rx | swing | 8.537e+04 (1% of range) | 90.6 % | 87.9 % | 8.537e+04 | 0.998 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | net.rx | deadband | 8.537e+04 (1% of range) | 90.7 % | 88.0 % | 8.537e+04 | 0.998 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | net.rx | gorilla | 0 | 68.9 % | 66.1 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | net.tx | swing | 8.537e+04 (1% of range) | 90.6 % | 87.9 % | 8.537e+04 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | net.tx | deadband | 8.537e+04 (1% of range) | 90.7 % | 88.0 % | 8.537e+04 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | net.tx | gorilla | 0 | 68.9 % | 66.0 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | all 5 series | swing | as above | n/a | 86.2 % | per metric | per metric | 0.993 MB/day against 7.171 MB/day raw |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | all 5 series | deadband | as above | n/a | 85.4 % | per metric | per metric | 1.048 MB/day against 7.171 MB/day raw |
| 2026-12-02 | dataset | mock mixed, seed 42, flush 30 s | all 5 series | gorilla | as above | n/a | 65.6 % | per metric | per metric | 2.465 MB/day against 7.171 MB/day raw |

## Live: Linux server

GitHub-hosted `ubuntu-24.04` runners with a raw agent and a swing agent side by side, five segments of 290 minutes
(idle, load, idle, load, idle), network epsilon of the swing agent 110 000 B/s.

- Rows marked "replay of the swing agent trace" replay the recorded real signal at epsilon 1 % of its range, the
  same definition as the dataset.
- The "swing vs raw agent" rows are the traffic the two agents really sent, with the agents' own epsilons
  (1 percentage point for CPU, memory, and disk, 110 000 B/s for the network).
- "swing (stored)" rows give the error of the points the backend stored at those epsilons. Their Y_norm can be large
  because a fixed epsilon is a big share of the small range of a quiet server: at idle the whole network range of
  the Linux runner (about 92 KB/s) is below 110 000 B/s. Y_max always stays within the epsilon.

Every measured point was stored: no missing and no extra point, and no bound violation.

| Date | Analysis | Trace | Metric | Filter | Epsilon | X streams only | X full body | Y_max | Y_norm | Notes |
|---|---|---|---|---|---|---|---|---|---|---|
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | cpu.usage | swing | 0.1432 to 0.203 (1% of range) | 58.8 % | 56.0 % | 0.2028 | 0.999 % | max Y_max/epsilon 0.999, hypothesis above |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | cpu.usage | deadband | 0.1432 to 0.203 (1% of range) | 54.4 % | 51.8 % | 0.01759 | 0.087 % | max Y_max/epsilon 0.087 |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | cpu.usage | gorilla | 0 | 51.3 % | 49.2 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | mem.used | swing | 0.04693 to 0.06412 (1% of range) | 98.2 % | 96.0 % | 0.06377 | 0.969 % | max Y_max/epsilon 0.995, hypothesis above |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | mem.used | deadband | 0.04693 to 0.06412 (1% of range) | 98.0 % | 95.6 % | 0.06401 | 0.972 % | max Y_max/epsilon 0.998 |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | mem.used | gorilla | 0 | 81.8 % | 78.5 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | disk.used | swing | 0.0001715 to 0.0001723 (1% of range) | 98.3 % | 96.2 % | 0.0001713 | 0.249 % | max Y_max/epsilon 0.994, hypothesis above |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | disk.used | deadband | 0.0001715 to 0.0001723 (1% of range) | 98.2 % | 95.9 % | 0.0001719 | 0.250 % | max Y_max/epsilon 0.998 |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | disk.used | gorilla | 0 | 92.8 % | 89.0 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | net.rx | swing | 524.6 to 922.4 (1% of range) | 69.2 % | 66.0 % | 916.9 | 0.994 % | max Y_max/epsilon 0.994, hypothesis above |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | net.rx | deadband | 524.6 to 922.4 (1% of range) | 72.8 % | 69.6 % | 921.9 | 0.999 % | max Y_max/epsilon 0.999 |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | net.rx | gorilla | 0 | 63.5 % | 60.9 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | net.tx | swing | 524.6 to 922.4 (1% of range) | 68.2 % | 65.1 % | 920 | 0.356 % | max Y_max/epsilon 0.997, hypothesis above |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | net.tx | deadband | 524.6 to 922.4 (1% of range) | 72.1 % | 68.9 % | 919.1 | 0.355 % | max Y_max/epsilon 0.996 |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | net.tx | gorilla | 0 | 63.5 % | 60.9 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | all 5 series | swing | as above | n/a | 75.9 % | per metric | per metric | 1.739 MB/day against 7.206 MB/day raw |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | all 5 series | deadband | as above | n/a | 76.3 % | per metric | per metric | 1.704 MB/day against 7.206 MB/day raw |
| 2026-12-03 | live | live linux idle, 14.5 h, replay of the swing agent trace, flush 30 s | all 5 series | gorilla | as above | n/a | 67.7 % | per metric | per metric | 2.327 MB/day against 7.206 MB/day raw |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | cpu.usage | swing | 0.9925 to 1 (1% of range) | 87.2 % | 83.8 % | 1 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | cpu.usage | deadband | 0.9925 to 1 (1% of range) | 81.6 % | 78.3 % | 1 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | cpu.usage | gorilla | 0 | 54.1 % | 51.8 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | mem.used | swing | 0.493 to 0.502 (1% of range) | 97.9 % | 95.5 % | 0.5019 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | mem.used | deadband | 0.493 to 0.502 (1% of range) | 96.9 % | 94.3 % | 0.5015 | 0.999 % | max Y_max/epsilon 0.999 |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | mem.used | gorilla | 0 | 77.9 % | 74.8 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | disk.used | swing | 0.02304 to 0.02439 (1% of range) | 97.6 % | 95.2 % | 0.02438 | 0.518 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | disk.used | deadband | 0.02304 to 0.02439 (1% of range) | 97.6 % | 95.2 % | 0.01489 | 0.316 % | max Y_max/epsilon 0.611 |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | disk.used | gorilla | 0 | 91.9 % | 88.1 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | net.rx | swing | 582.2 to 1.014e+04 (1% of range) | 77.5 % | 74.0 % | 1.013e+04 | 0.002 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | net.rx | deadband | 582.2 to 1.014e+04 (1% of range) | 78.7 % | 75.2 % | 1.012e+04 | 0.002 % | max Y_max/epsilon 0.999 |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | net.rx | gorilla | 0 | 61.1 % | 58.6 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | net.tx | swing | 582.2 to 1.014e+04 (1% of range) | 86.9 % | 83.0 % | 1.014e+04 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | net.tx | deadband | 582.2 to 1.014e+04 (1% of range) | 82.7 % | 79.0 % | 1.013e+04 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | net.tx | gorilla | 0 | 60.4 % | 58.0 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | all 5 series | swing | as above | n/a | 86.3 % | per metric | per metric | 0.988 MB/day against 7.206 MB/day raw |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | all 5 series | deadband | as above | n/a | 84.4 % | per metric | per metric | 1.125 MB/day against 7.206 MB/day raw |
| 2026-12-03 | live | live linux load, 9.7 h, replay of the swing agent trace, flush 30 s | all 5 series | gorilla | as above | n/a | 66.3 % | per metric | per metric | 2.431 MB/day against 7.206 MB/day raw |
| 2026-12-03 | live | live linux idle, 14.5 h, two agents on one runner | cpu.usage | swing (stored) | 1 | n/a | n/a | 1 | 4.926 % | measured Y of the stored samples, 52197 points, missing 0 |
| 2026-12-03 | live | live linux idle, 14.5 h, two agents on one runner | disk.used | swing (stored) | 1 | n/a | n/a | 0.00118 | 6.849 % | measured Y of the stored samples, 52200 points, missing 0 |
| 2026-12-03 | live | live linux idle, 14.5 h, two agents on one runner | mem.used | swing (stored) | 1 | n/a | n/a | 0.9946 | 15.512 % | measured Y of the stored samples, 52200 points, missing 0 |
| 2026-12-03 | live | live linux idle, 14.5 h, two agents on one runner | net.rx | swing (stored) | 1.1e+05 | n/a | n/a | 7.335e+04 | 79.521 % | measured Y of the stored samples, 52197 points, missing 0 |
| 2026-12-03 | live | live linux idle, 14.5 h, two agents on one runner | net.tx | swing (stored) | 1.1e+05 | n/a | n/a | 1.1e+05 | 42.516 % | measured Y of the stored samples, 52197 points, missing 0 |
| 2026-12-03 | live | live linux idle, 14.5 h, two agents on one runner | all 5 series | swing vs raw agent | live | n/a | 92.6 % | per metric | per metric | measured payload_bytes: 0.536 MB/day against 7.206 MB/day |
| 2026-12-03 | live | live linux load, 9.7 h, two agents on one runner | cpu.usage | swing (stored) | 1 | n/a | n/a | 1 | 1.000 % | measured Y of the stored samples, 34806 points, missing 0 |
| 2026-12-03 | live | live linux load, 9.7 h, two agents on one runner | disk.used | swing (stored) | 1 | n/a | n/a | 0.9926 | 40.698 % | measured Y of the stored samples, 34808 points, missing 0 |
| 2026-12-03 | live | live linux load, 9.7 h, two agents on one runner | mem.used | swing (stored) | 1 | n/a | n/a | 0.9999 | 1.992 % | measured Y of the stored samples, 34808 points, missing 0 |
| 2026-12-03 | live | live linux load, 9.7 h, two agents on one runner | net.rx | swing (stored) | 1.1e+05 | n/a | n/a | 1.1e+05 | 0.027 % | measured Y of the stored samples, 34806 points, missing 0 |
| 2026-12-03 | live | live linux load, 9.7 h, two agents on one runner | net.tx | swing (stored) | 1.1e+05 | n/a | n/a | 1.096e+05 | 10.817 % | measured Y of the stored samples, 34806 points, missing 0 |
| 2026-12-03 | live | live linux load, 9.7 h, two agents on one runner | all 5 series | swing vs raw agent | live | n/a | 91.8 % | per metric | per metric | measured payload_bytes: 0.593 MB/day against 7.206 MB/day |

## Live: Windows server

GitHub-hosted `windows-2025` runners, set up like the Linux ones; the agents run as Windows services.

The idle segments of Windows are not fully quiet: about two hours into each one the runner shows background
activity (CPU up to 96 %, network receive up to 67 MB/s). Two missed ticks were filled by the reconstruction; there
were no missing and no extra points, and no bound violation.

| Date | Analysis | Trace | Metric | Filter | Epsilon | X streams only | X full body | Y_max | Y_norm | Notes |
|---|---|---|---|---|---|---|---|---|---|---|
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | cpu.usage | swing | 0.5643 to 0.9606 (1% of range) | 71.5 % | 67.6 % | 0.9606 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | cpu.usage | deadband | 0.5643 to 0.9606 (1% of range) | 67.7 % | 64.0 % | 0.9603 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | cpu.usage | gorilla | 0 | 46.4 % | 44.5 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | mem.used | swing | 0.0696 to 0.07758 (1% of range) | 98.0 % | 95.4 % | 0.07757 | 0.940 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | mem.used | deadband | 0.0696 to 0.07758 (1% of range) | 97.8 % | 95.1 % | 0.07753 | 0.940 % | max Y_max/epsilon 0.999 |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | mem.used | gorilla | 0 | 65.8 % | 63.2 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | disk.used | swing | 0.002818 to 0.003856 (1% of range) | 98.2 % | 95.7 % | 0.003792 | 0.948 % | max Y_max/epsilon 0.983, hypothesis above |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | disk.used | deadband | 0.002818 to 0.003856 (1% of range) | 98.2 % | 95.7 % | 0.003848 | 0.962 % | max Y_max/epsilon 0.998 |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | disk.used | gorilla | 0 | 93.0 % | 89.2 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | net.rx | swing | 3.803e+04 to 3.82e+04 (1% of range) | 98.2 % | 95.7 % | 3.816e+04 | 0.056 % | max Y_max/epsilon 0.999, hypothesis above |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | net.rx | deadband | 3.803e+04 to 3.82e+04 (1% of range) | 98.1 % | 95.6 % | 3.802e+04 | 0.056 % | max Y_max/epsilon 0.995 |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | net.rx | gorilla | 0 | 64.1 % | 61.5 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | net.tx | swing | 3.803e+04 to 3.82e+04 (1% of range) | 98.2 % | 95.7 % | 3.816e+04 | 0.999 % | max Y_max/epsilon 0.999, hypothesis above |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | net.tx | deadband | 3.803e+04 to 3.82e+04 (1% of range) | 98.0 % | 95.5 % | 3.735e+04 | 0.978 % | max Y_max/epsilon 0.978 |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | net.tx | gorilla | 0 | 64.3 % | 61.7 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | all 5 series | swing | as above | n/a | 90.0 % | per metric | per metric | 0.718 MB/day against 7.206 MB/day raw |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | all 5 series | deadband | as above | n/a | 89.2 % | per metric | per metric | 0.778 MB/day against 7.206 MB/day raw |
| 2026-12-03 | live | live windows idle, 14.5 h, replay of the swing agent trace, flush 30 s | all 5 series | gorilla | as above | n/a | 64.0 % | per metric | per metric | 2.593 MB/day against 7.206 MB/day raw |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | cpu.usage | swing | 1 (1% of range) | 75.2 % | 71.5 % | 1 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | cpu.usage | deadband | 1 (1% of range) | 71.5 % | 68.0 % | 0.9998 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | cpu.usage | gorilla | 0 | 50.2 % | 48.2 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | mem.used | swing | 0.3681 to 0.5112 (1% of range) | 96.8 % | 94.0 % | 0.5112 | 0.991 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | mem.used | deadband | 0.3681 to 0.5112 (1% of range) | 95.5 % | 92.5 % | 0.51 | 0.989 % | max Y_max/epsilon 0.998 |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | mem.used | gorilla | 0 | 61.2 % | 58.7 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | disk.used | swing | 0.02388 to 0.04309 (1% of range) | 97.8 % | 95.3 % | 0.04307 | 0.644 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | disk.used | deadband | 0.02388 to 0.04309 (1% of range) | 97.7 % | 95.1 % | 0.04303 | 0.644 % | max Y_max/epsilon 0.999 |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | disk.used | gorilla | 0 | 92.3 % | 88.6 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | net.rx | swing | 3.808e+04 to 3.825e+04 (1% of range) | 83.9 % | 81.2 % | 3.824e+04 | 0.041 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | net.rx | deadband | 3.808e+04 to 3.825e+04 (1% of range) | 84.5 % | 81.8 % | 3.823e+04 | 0.041 % | max Y_max/epsilon 0.999 |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | net.rx | gorilla | 0 | 59.6 % | 57.1 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | net.tx | swing | 3.808e+04 to 3.825e+04 (1% of range) | 98.0 % | 95.5 % | 3.825e+04 | 1.000 % | max Y_max/epsilon 1.000, hypothesis above |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | net.tx | deadband | 3.808e+04 to 3.825e+04 (1% of range) | 97.9 % | 95.5 % | 3.823e+04 | 0.999 % | max Y_max/epsilon 0.999 |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | net.tx | gorilla | 0 | 59.6 % | 57.2 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | all 5 series | swing | as above | n/a | 87.5 % | per metric | per metric | 0.901 MB/day against 7.206 MB/day raw |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | all 5 series | deadband | as above | n/a | 86.6 % | per metric | per metric | 0.966 MB/day against 7.206 MB/day raw |
| 2026-12-03 | live | live windows load, 9.7 h, replay of the swing agent trace, flush 30 s | all 5 series | gorilla | as above | n/a | 62.0 % | per metric | per metric | 2.741 MB/day against 7.206 MB/day raw |
| 2026-12-03 | live | live windows idle, 14.5 h, two agents on one runner | cpu.usage | swing (stored) | 1 | n/a | n/a | 1 | 1.041 % | measured Y of the stored samples, 52203 points, missing 0 |
| 2026-12-03 | live | live windows idle, 14.5 h, two agents on one runner | disk.used | swing (stored) | 1 | n/a | n/a | 0.3017 | 78.256 % | measured Y of the stored samples, 52206 points, missing 0 |
| 2026-12-03 | live | live windows idle, 14.5 h, two agents on one runner | mem.used | swing (stored) | 1 | n/a | n/a | 0.9978 | 12.861 % | measured Y of the stored samples, 52206 points, missing 0 |
| 2026-12-03 | live | live windows idle, 14.5 h, two agents on one runner | net.rx | swing (stored) | 1.1e+05 | n/a | n/a | 1.05e+05 | 0.155 % | measured Y of the stored samples, 52203 points, missing 0 |
| 2026-12-03 | live | live windows idle, 14.5 h, two agents on one runner | net.tx | swing (stored) | 1.1e+05 | n/a | n/a | 1.098e+05 | 2.876 % | measured Y of the stored samples, 52203 points, missing 0 |
| 2026-12-03 | live | live windows idle, 14.5 h, two agents on one runner | all 5 series | swing vs raw agent | live | n/a | 91.0 % | per metric | per metric | measured payload_bytes: 0.649 MB/day against 7.206 MB/day |
| 2026-12-03 | live | live windows load, 9.7 h, two agents on one runner | cpu.usage | swing (stored) | 1 | n/a | n/a | 1 | 1.000 % | measured Y of the stored samples, 34815 points, missing 0 |
| 2026-12-03 | live | live windows load, 9.7 h, two agents on one runner | disk.used | swing (stored) | 1 | n/a | n/a | 0.9972 | 23.143 % | measured Y of the stored samples, 34817 points, missing 0 |
| 2026-12-03 | live | live windows load, 9.7 h, two agents on one runner | mem.used | swing (stored) | 1 | n/a | n/a | 1 | 1.956 % | measured Y of the stored samples, 34817 points, missing 0 |
| 2026-12-03 | live | live windows load, 9.7 h, two agents on one runner | net.rx | swing (stored) | 1.1e+05 | n/a | n/a | 1.1e+05 | 0.117 % | measured Y of the stored samples, 34815 points, missing 0 |
| 2026-12-03 | live | live windows load, 9.7 h, two agents on one runner | net.tx | swing (stored) | 1.1e+05 | n/a | n/a | 1.099e+05 | 2.873 % | measured Y of the stored samples, 34815 points, missing 0 |
| 2026-12-03 | live | live windows load, 9.7 h, two agents on one runner | all 5 series | swing vs raw agent | live | n/a | 88.3 % | per metric | per metric | measured payload_bytes: 0.843 MB/day against 7.206 MB/day |
