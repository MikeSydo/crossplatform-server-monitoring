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
| Live Linux (10-minute check) | idle | 7.199 MB | 1.981 MB | 72.5 % | 1.0 % |
| Live Linux (10-minute check) | load | 7.213 MB | 1.785 MB | 75.3 % | 1.0 % |
| Live Windows (10-minute check) | idle | 7.213 MB | 1.694 MB | 76.5 % | 1.0 % |
| Live Windows (10-minute check) | load | 7.212 MB | 1.815 MB | 74.8 % | 1.0 % |

The live rows come from a 10-minute check run and are replaced by the day-long run.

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

GitHub-hosted `ubuntu-24.04` runner with a raw agent and a swing agent side by side. Rows marked "replay of the
swing agent trace" replay the recorded real signal at epsilon 1 % of its range; the "swing vs raw agent" row is the
traffic the two agents really sent, with the agents' own epsilons (1 percentage point for CPU, memory, and disk,
50 000 B/s for the network). "swing (stored)" rows give the error of the points the backend stored at those
epsilons; their Y_norm is large because 1 percentage point is a big share of the small range a quiet server shows
in 10 minutes, while Y_max always stays within the epsilon.

Status: 10-minute check run (one idle and one load segment). To be replaced by the day-long run.

| Date | Analysis | Trace | Metric | Filter | Epsilon | X streams only | X full body | Y_max | Y_norm | Notes |
|---|---|---|---|---|---|---|---|---|---|---|
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | cpu.usage | swing | 0.1403 (1% of range) | 52.9 % | 50.7 % | 0.1155 | 0.823 % | max Y_max/epsilon 0.823, hypothesis above |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | cpu.usage | deadband | 0.1403 (1% of range) | 51.4 % | 49.3 % | 0.01382 | 0.098 % | max Y_max/epsilon 0.098 |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | cpu.usage | gorilla | 0 | 48.8 % | 46.8 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | mem.used | swing | 0.01897 (1% of range) | 93.8 % | 90.1 % | 0.01895 | 0.999 % | max Y_max/epsilon 0.999, hypothesis above |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | mem.used | deadband | 0.01897 (1% of range) | 93.4 % | 89.8 % | 0.01887 | 0.995 % | max Y_max/epsilon 0.995 |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | mem.used | gorilla | 0 | 78.8 % | 75.5 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | disk.used | swing | 1.121e-05 (1% of range) | 95.4 % | 92.2 % | 1.076e-05 | 0.960 % | max Y_max/epsilon 0.960, hypothesis above |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | disk.used | deadband | 1.121e-05 (1% of range) | 96.1 % | 92.3 % | 1.058e-05 | 0.943 % | max Y_max/epsilon 0.943 |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | disk.used | gorilla | 0 | 92.9 % | 89.1 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | net.rx | swing | 435.3 (1% of range) | 67.9 % | 65.1 % | 433.7 | 0.996 % | max Y_max/epsilon 0.996, hypothesis above |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | net.rx | deadband | 435.3 (1% of range) | 71.7 % | 68.7 % | 433 | 0.995 % | max Y_max/epsilon 0.995 |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | net.rx | gorilla | 0 | 62.8 % | 60.2 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | net.tx | swing | 435.3 (1% of range) | 67.0 % | 64.2 % | 382.2 | 0.196 % | max Y_max/epsilon 0.878, hypothesis above |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | net.tx | deadband | 435.3 (1% of range) | 71.1 % | 68.2 % | 359.9 | 0.185 % | max Y_max/epsilon 0.827 |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | net.tx | gorilla | 0 | 62.0 % | 59.5 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | all 5 series | swing | as above | n/a | 72.5 % | per metric | per metric | 1.981 MB/day against 7.199 MB/day raw |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | all 5 series | deadband | as above | n/a | 73.7 % | per metric | per metric | 1.896 MB/day against 7.199 MB/day raw |
| 2026-12-02 | live | live linux idle, 0.2 h, replay of the swing agent trace, flush 30 s | all 5 series | gorilla | as above | n/a | 66.2 % | per metric | per metric | 2.431 MB/day against 7.199 MB/day raw |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | cpu.usage | swing | 0.46 (1% of range) | 63.8 % | 60.9 % | 0.4583 | 0.996 % | max Y_max/epsilon 0.996, hypothesis above |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | cpu.usage | deadband | 0.46 (1% of range) | 61.0 % | 58.2 % | 0.3245 | 0.705 % | max Y_max/epsilon 0.705 |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | cpu.usage | gorilla | 0 | 48.6 % | 46.5 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | mem.used | swing | 0.3677 (1% of range) | 95.8 % | 92.5 % | 0.3614 | 0.983 % | max Y_max/epsilon 0.983, hypothesis above |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | mem.used | deadband | 0.3677 (1% of range) | 84.7 % | 81.8 % | 0.3658 | 0.995 % | max Y_max/epsilon 0.995 |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | mem.used | gorilla | 0 | 67.9 % | 65.0 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | disk.used | swing | 0.01474 (1% of range) | 96.4 % | 94.0 % | 0.01452 | 0.985 % | max Y_max/epsilon 0.985, hypothesis above |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | disk.used | deadband | 0.01474 (1% of range) | 95.4 % | 93.0 % | 0.001275 | 0.086 % | max Y_max/epsilon 0.086 |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | disk.used | gorilla | 0 | 90.0 % | 86.1 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | net.rx | swing | 2014 (1% of range) | 67.5 % | 64.4 % | 2010 | 0.023 % | max Y_max/epsilon 0.998, hypothesis above |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | net.rx | deadband | 2014 (1% of range) | 68.2 % | 65.1 % | 2002 | 0.023 % | max Y_max/epsilon 0.994 |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | net.rx | gorilla | 0 | 59.9 % | 57.3 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | net.tx | swing | 2014 (1% of range) | 67.5 % | 64.4 % | 2002 | 0.994 % | max Y_max/epsilon 0.994, hypothesis above |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | net.tx | deadband | 2014 (1% of range) | 71.1 % | 67.9 % | 1903 | 0.945 % | max Y_max/epsilon 0.945 |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | net.tx | gorilla | 0 | 59.1 % | 56.5 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | all 5 series | swing | as above | n/a | 75.3 % | per metric | per metric | 1.785 MB/day against 7.213 MB/day raw |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | all 5 series | deadband | as above | n/a | 73.2 % | per metric | per metric | 1.933 MB/day against 7.213 MB/day raw |
| 2026-12-02 | live | live linux load, 0.2 h, replay of the swing agent trace, flush 30 s | all 5 series | gorilla | as above | n/a | 62.3 % | per metric | per metric | 2.719 MB/day against 7.213 MB/day raw |
| 2026-12-02 | live | live linux idle, 0.2 h, two agents on one runner | cpu.usage | swing (stored) | 1 | n/a | n/a | 0.9974 | 7.107 % | measured Y of the stored samples, 599 points, missing 0 |
| 2026-12-02 | live | live linux idle, 0.2 h, two agents on one runner | disk.used | swing (stored) | 1 | n/a | n/a | 0.0002036 | 18.160 % | measured Y of the stored samples, 600 points, missing 0 |
| 2026-12-02 | live | live linux idle, 0.2 h, two agents on one runner | mem.used | swing (stored) | 1 | n/a | n/a | 0.9929 | 52.349 % | measured Y of the stored samples, 600 points, missing 0 |
| 2026-12-02 | live | live linux idle, 0.2 h, two agents on one runner | net.rx | swing (stored) | 5e+04 | n/a | n/a | 3.171e+04 | 72.852 % | measured Y of the stored samples, 599 points, missing 0 |
| 2026-12-02 | live | live linux idle, 0.2 h, two agents on one runner | net.tx | swing (stored) | 5e+04 | n/a | n/a | 4.33e+04 | 22.205 % | measured Y of the stored samples, 599 points, missing 0 |
| 2026-12-02 | live | live linux idle, 0.2 h, two agents on one runner | all 5 series | swing vs raw agent | live | n/a | 90.8 % | per metric | per metric | measured payload_bytes: 0.665 MB/day against 7.199 MB/day |
| 2026-12-02 | live | live linux load, 0.2 h, two agents on one runner | cpu.usage | swing (stored) | 1 | n/a | n/a | 0.9997 | 2.173 % | measured Y of the stored samples, 600 points, missing 0 |
| 2026-12-02 | live | live linux load, 0.2 h, two agents on one runner | disk.used | swing (stored) | 1 | n/a | n/a | 0.8768 | 59.473 % | measured Y of the stored samples, 601 points, missing 0 |
| 2026-12-02 | live | live linux load, 0.2 h, two agents on one runner | mem.used | swing (stored) | 1 | n/a | n/a | 0.9992 | 2.717 % | measured Y of the stored samples, 601 points, missing 0 |
| 2026-12-02 | live | live linux load, 0.2 h, two agents on one runner | net.rx | swing (stored) | 5e+04 | n/a | n/a | 4.878e+04 | 0.570 % | measured Y of the stored samples, 600 points, missing 0 |
| 2026-12-02 | live | live linux load, 0.2 h, two agents on one runner | net.tx | swing (stored) | 5e+04 | n/a | n/a | 3.982e+04 | 19.769 % | measured Y of the stored samples, 600 points, missing 0 |
| 2026-12-02 | live | live linux load, 0.2 h, two agents on one runner | all 5 series | swing vs raw agent | live | n/a | 88.4 % | per metric | per metric | measured payload_bytes: 0.838 MB/day against 7.213 MB/day |

## Live: Windows server

GitHub-hosted `windows-2025` runner, set up like the Linux one; the agents run as Windows services.

Status: 10-minute check run (one idle and one load segment). To be replaced by the day-long run.

| Date | Analysis | Trace | Metric | Filter | Epsilon | X streams only | X full body | Y_max | Y_norm | Notes |
|---|---|---|---|---|---|---|---|---|---|---|
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | cpu.usage | swing | 0.4614 (1% of range) | 61.5 % | 58.6 % | 0.4605 | 0.998 % | max Y_max/epsilon 0.998, hypothesis above |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | cpu.usage | deadband | 0.4614 (1% of range) | 56.4 % | 53.9 % | 0.4583 | 0.993 % | max Y_max/epsilon 0.993 |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | cpu.usage | gorilla | 0 | 46.9 % | 44.9 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | mem.used | swing | 0.0611 (1% of range) | 94.7 % | 91.7 % | 0.06104 | 0.999 % | max Y_max/epsilon 0.999, hypothesis above |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | mem.used | deadband | 0.0611 (1% of range) | 92.4 % | 88.7 % | 0.06098 | 0.998 % | max Y_max/epsilon 0.998 |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | mem.used | gorilla | 0 | 58.3 % | 55.9 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | disk.used | swing | 0.001643 (1% of range) | 96.8 % | 93.9 % | 0.001305 | 0.794 % | max Y_max/epsilon 0.794, hypothesis above |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | disk.used | deadband | 0.001643 (1% of range) | 97.4 % | 94.8 % | 0.001608 | 0.979 % | max Y_max/epsilon 0.979 |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | disk.used | gorilla | 0 | 90.3 % | 86.4 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | net.rx | swing | 905.3 (1% of range) | 73.2 % | 69.8 % | 891 | 0.984 % | max Y_max/epsilon 0.984, hypothesis above |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | net.rx | deadband | 905.3 (1% of range) | 77.8 % | 74.3 % | 897.2 | 0.991 % | max Y_max/epsilon 0.991 |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | net.rx | gorilla | 0 | 60.4 % | 57.8 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | net.tx | swing | 905.3 (1% of range) | 71.7 % | 68.4 % | 798.3 | 0.687 % | max Y_max/epsilon 0.882, hypothesis above |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | net.tx | deadband | 905.3 (1% of range) | 76.0 % | 72.6 % | 886.4 | 0.762 % | max Y_max/epsilon 0.979 |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | net.tx | gorilla | 0 | 60.3 % | 57.7 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | all 5 series | swing | as above | n/a | 76.5 % | per metric | per metric | 1.694 MB/day against 7.213 MB/day raw |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | all 5 series | deadband | as above | n/a | 76.9 % | per metric | per metric | 1.670 MB/day against 7.213 MB/day raw |
| 2026-12-02 | live | live windows idle, 0.2 h, replay of the swing agent trace, flush 30 s | all 5 series | gorilla | as above | n/a | 60.5 % | per metric | per metric | 2.846 MB/day against 7.213 MB/day raw |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | cpu.usage | swing | 0.5566 (1% of range) | 60.8 % | 58.0 % | 0.5561 | 0.999 % | max Y_max/epsilon 0.999, hypothesis above |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | cpu.usage | deadband | 0.5566 (1% of range) | 56.9 % | 54.3 % | 0.5565 | 1.000 % | max Y_max/epsilon 1.000 |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | cpu.usage | gorilla | 0 | 46.6 % | 44.6 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | mem.used | swing | 0.3609 (1% of range) | 95.8 % | 92.5 % | 0.3607 | 0.999 % | max Y_max/epsilon 0.999, hypothesis above |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | mem.used | deadband | 0.3609 (1% of range) | 84.2 % | 81.1 % | 0.3603 | 0.998 % | max Y_max/epsilon 0.998 |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | mem.used | gorilla | 0 | 56.1 % | 53.7 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | disk.used | swing | 0.01258 (1% of range) | 95.5 % | 93.0 % | 0.01249 | 0.993 % | max Y_max/epsilon 0.993, hypothesis above |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | disk.used | deadband | 0.01258 (1% of range) | 95.4 % | 92.7 % | 0.005986 | 0.476 % | max Y_max/epsilon 0.476 |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | disk.used | gorilla | 0 | 88.5 % | 84.7 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | net.rx | swing | 1221 (1% of range) | 69.4 % | 66.2 % | 1184 | 0.005 % | max Y_max/epsilon 0.970, hypothesis above |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | net.rx | deadband | 1221 (1% of range) | 69.2 % | 66.1 % | 1112 | 0.005 % | max Y_max/epsilon 0.911 |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | net.rx | gorilla | 0 | 56.7 % | 54.3 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | net.tx | swing | 1221 (1% of range) | 67.5 % | 64.4 % | 1187 | 0.972 % | max Y_max/epsilon 0.972, hypothesis above |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | net.tx | deadband | 1221 (1% of range) | 71.9 % | 68.7 % | 1196 | 0.979 % | max Y_max/epsilon 0.979 |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | net.tx | gorilla | 0 | 55.5 % | 53.1 % | 0 | 0.000 % | lossless, level 3 |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | all 5 series | swing | as above | n/a | 74.8 % | per metric | per metric | 1.815 MB/day against 7.212 MB/day raw |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | all 5 series | deadband | as above | n/a | 72.6 % | per metric | per metric | 1.978 MB/day against 7.212 MB/day raw |
| 2026-12-02 | live | live windows load, 0.2 h, replay of the swing agent trace, flush 30 s | all 5 series | gorilla | as above | n/a | 58.1 % | per metric | per metric | 3.022 MB/day against 7.212 MB/day raw |
| 2026-12-02 | live | live windows idle, 0.2 h, two agents on one runner | cpu.usage | swing (stored) | 1 | n/a | n/a | 0.9998 | 2.167 % | measured Y of the stored samples, 600 points, missing 0 |
| 2026-12-02 | live | live windows idle, 0.2 h, two agents on one runner | disk.used | swing (stored) | 1 | n/a | n/a | 0.1154 | 70.231 % | measured Y of the stored samples, 601 points, missing 0 |
| 2026-12-02 | live | live windows idle, 0.2 h, two agents on one runner | mem.used | swing (stored) | 1 | n/a | n/a | 0.9951 | 16.287 % | measured Y of the stored samples, 601 points, missing 0 |
| 2026-12-02 | live | live windows idle, 0.2 h, two agents on one runner | net.rx | swing (stored) | 5e+04 | n/a | n/a | 4.952e+04 | 54.696 % | measured Y of the stored samples, 600 points, missing 0 |
| 2026-12-02 | live | live windows idle, 0.2 h, two agents on one runner | net.tx | swing (stored) | 5e+04 | n/a | n/a | 4.137e+04 | 35.576 % | measured Y of the stored samples, 600 points, missing 0 |
| 2026-12-02 | live | live windows idle, 0.2 h, two agents on one runner | all 5 series | swing vs raw agent | live | n/a | 89.7 % | per metric | per metric | measured payload_bytes: 0.743 MB/day against 7.213 MB/day |
| 2026-12-02 | live | live windows load, 0.2 h, two agents on one runner | cpu.usage | swing (stored) | 1 | n/a | n/a | 0.9967 | 1.791 % | measured Y of the stored samples, 602 points, missing 0 |
| 2026-12-02 | live | live windows load, 0.2 h, two agents on one runner | disk.used | swing (stored) | 1 | n/a | n/a | 0.6237 | 49.578 % | measured Y of the stored samples, 603 points, missing 0 |
| 2026-12-02 | live | live windows load, 0.2 h, two agents on one runner | mem.used | swing (stored) | 1 | n/a | n/a | 0.9987 | 2.768 % | measured Y of the stored samples, 603 points, missing 0 |
| 2026-12-02 | live | live windows load, 0.2 h, two agents on one runner | net.rx | swing (stored) | 5e+04 | n/a | n/a | 4.995e+04 | 0.212 % | measured Y of the stored samples, 602 points, missing 0 |
| 2026-12-02 | live | live windows load, 0.2 h, two agents on one runner | net.tx | swing (stored) | 5e+04 | n/a | n/a | 4.993e+04 | 40.888 % | measured Y of the stored samples, 602 points, missing 0 |
| 2026-12-02 | live | live windows load, 0.2 h, two agents on one runner | all 5 series | swing vs raw agent | live | n/a | 86.7 % | per metric | per metric | measured payload_bytes: 0.962 MB/day against 7.212 MB/day |
