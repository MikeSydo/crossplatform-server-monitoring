# TELEMETRY_PIPELINE.md

Agent-side pipeline detail. It extends `COURSEWORK_CONTEXT.md` (A5 and part B) and `AGENTS.md` and does not repeat them. System-level flows are in `ARCHITECTURE.md`.

Status markers: unmarked statements are decided. "Proposed" items need developer approval before implementation. The envelope layout in section 6 is approved but stays a draft until the first implementation fixes protocol version 1.

## 1. Stages

```text
S0 sample -> S1 lossy filter -> S2 anchor policy -> S3 Gorilla -> S4 envelope -> S5 outbox -> S6 send
(per series: S1, S2, S3)                                                         (per agent: S4 to S6)
```

One tick yields one sample per series. Each series (`cpu.usage`, `mem.used`, `disk.used`, `net.rx`, `net.tx`) has its own filter, anchor policy, epsilon, and encoder with constant-size state. Streams meet only when a batch is sealed.

| Stage | Input to output | State | Owner |
|---|---|---|---|
| S0 Sampling | OS counters to `MetricPoint` | previous counters for rates | `IMetricCollector` in Agent |
| S1 Lossy filter | sample to 0 or 1 final knot | Swing: start point and two slopes. Deadband: last emitted value | `ILossyFilter` in Shared |
| S2 Anchor policy | last knot time and now to a flush decision | none | Shared |
| S3 Gorilla | knot to bits in a per-series buffer | previous timestamp, delta, value bits, leading and trailing zeros, bit position | Shared |
| S4 Envelope | streams and counters to one body | none | Shared |
| S5 Outbox | sealed body to a durable FIFO | SQLite rows (should-have) or in-memory ring | Agent |
| S6 Transport | oldest body to HTTP POST | backoff state | Agent |

## 2. S0 Sampling

- `PeriodicTimer` at 1 s. Timestamp is whole Unix seconds of the tick, so regular samples have delta-of-delta 0.
- Linux: CPU % from deltas of the aggregate `cpu` line in `/proc/stat`. RAM used % is `(MemTotal - MemAvailable) / MemTotal` from `/proc/meminfo`. Network bytes per second from `/proc/net/dev` byte-counter deltas (excluding `lo`) divided by measured elapsed time. Disk used % via `DriveInfo`.
- Windows: PDH `\Processor(_Total)\% Processor Time`, `\Network Interface(*)\Bytes Received/sec` and `Bytes Sent/sec`, added by their English names so localized Windows works. When the legacy Processor object is missing, CPU uses the same counter of `Processor Information`. Memory through `GlobalMemoryStatusEx`.
- Delta-based metrics produce nothing on the first tick. A counter that goes backwards skips one sample. A missed tick is a gap that S1 must see. A collector that throws yields no sample for that tick, and one that cannot start is left out with a logged error, so the other series keep flowing.
- Hot path reads into a reused pooled buffer and parses spans. No strings, no LINQ.

## 3. S1 Lossy filter and reconstruction

Contract: for every raw sample, `|v(t) - v_hat(t)| <= epsilon`, where `v_hat` is the backend reconstruction for that filter.

| Filter | Knot values | Backend reconstruction | State |
|---|---|---|---|
| Swing | On the fitted line, not raw samples | Linear interpolation between knots | about 48 bytes |
| Deadband | Raw samples that differ from the last emitted value by more than epsilon | Step-hold: value stays until the next knot | about 16 bytes |
| Pass-through | Every sample | Linear (exact) | none. This is baseline level 3 (Gorilla, Y = 0) |

Rules:
- The reconstruction method is selected by algorithm ID. Linear interpolation is wrong for Deadband: with epsilon 1 and samples 10, 10, 10, 10, 20 the knots are (0, 10) and (4, 20), and interpolation yields 17.5 at t = 3 where the true value is 10.
- One reconstruction implementation lives in `Monitoring.Shared`. The backend and the error-bound tests both call it.
- Swing closes a segment when a sample leaves the slope interval. The closing knot sits at the previous sample time with any value inside the interval (the implementation takes the middle slope), and it starts the next segment.
- If two consecutive samples are more than 2 s apart, the filter flushes, resets, and starts a new segment. The backend does not interpolate across that gap.
- Run-start marker (`GOAL.md` decision A19): knots of one segment can be up to `T_max` apart, so knot spacing alone cannot show a gap. The first knot of every run (pipeline start, first sample after a gap) is therefore written to the stream twice, with the same time and value. The backend stores it once and does not join it to the knot before it. Any other repeated or decreasing knot time is rejected.
- The backend also never joins two knots that are more than `T_max` apart. Anchors make this true for every run, and it bounds the reconstruction to `T_max - 1` points per knot.
- Epsilon travels as float32. The filter works with that float32 value, so the guarantee holds for the epsilon stored by the backend.
- Interface sketch: `bool TryAdd(in MetricPoint sample, out MetricPoint knot)`, `bool TryFlush(out MetricPoint knot)`, `void Reset()`, plus `Epsilon` and `Algorithm`.

## 4. S2 Anchor policy

- A knot must leave the agent at least every `T_max = 60 s`. Without it a flat signal is indistinguishable from a dead agent and the last segment cannot be drawn.
- The anchor is a filter flush, not a raw sample. When `now - lastKnotTime >= T_max`, the policy calls `filter.TryFlush`.
  - Swing: close the open segment at the latest sample with a value inside the current slope interval, then start the next segment from that knot. Injecting the raw sample could break epsilon for earlier points of the segment.
  - Deadband: repeat the last emitted value at the current time. Exact under step-hold, costs 1 value bit in Gorilla.
- Samples 2 s apart (a missed tick, not a gap) can step over `T_max`. If the next sample is more than `T_max` after the last knot, the flush happens at the previous sample first, so two knots of a run are never more than `T_max` apart.
- Cost is at most one extra knot per series per 60 s. Anchors are counted in `anchor_count`. A flush before a gap or at shutdown is not an anchor.
- Consequence: inside a run knot spacing is 1 to 60 s and the run-start marker has delta 0, so timestamp delta-of-delta stays within [-60, 60] and fits the 7-bit class.

## 5. S3 Gorilla encoding

Following Pelkonen et al. (VLDB 2015). Timestamps and values are coded separately. Scope differs from the paper: one self-contained stream per series per batch, so a lost or rejected batch never corrupts the next one. The first knot is written in full.

Timestamps (delta-of-delta D; the first delta is coded against 0):

| D | Prefix | Payload bits | Total bits |
|---|---|---|---|
| first knot | none | 64 | 64 |
| 0 | `0` | 0 | 1 |
| [-63, 64] | `10` | 7 | 9 |
| [-255, 256] | `110` | 9 | 12 |
| [-2047, 2048] | `1110` | 12 | 16 |
| other | `1111` | 32 | 36 |

Values (XOR with the previous value bits):

| Case | Control | Bits |
|---|---|---|
| first knot | raw 64-bit double | 64 |
| XOR = 0 | `0` | 1 |
| meaningful bits fit the previous window | `10` + bits | 2 + window |
| new window | `11` + 5-bit leading zeros + 6-bit length + bits | 13 + meaningful |

- Leading zeros are capped at 31. A meaningful length of 64 is stored as 0.
- Bit order and payloads (`GOAL.md` decision A22): bits are written most significant first, and the last byte is padded with zero bits. The first knot is the timestamp as a 64-bit two's complement integer followed by the IEEE 754 bits of the value. Payloads of the `10`, `110`, and `1110` classes are offset-binary: D minus the lower bound of the range (D + 63, D + 255, D + 2047). The `1111` class carries D as a 32-bit two's complement integer. The encoder refuses a knot whose D does not fit 32 bits.
- Bit tools: `BitOperations.LeadingZeroCount`, `TrailingZeroCount`, `BitConverter.DoubleToUInt64Bits`.
- Encoder state is a plain struct held between appends. `BitWriter` is a `ref struct` created over the rented buffer for each append, because a `ref struct` cannot be a field.
- Worst case per knot is 36 + 77 = 113 bits. With one knot per second and a 30 s flush a stream needs at most about 426 bytes, so a 1 KiB buffer from `ArrayPool<byte>.Shared` never grows. A longer stream (only the mock feeder with a long flush) moves to a larger rented buffer.
- Decoding requires the knot count from the section header. The decoder rejects a stream that is truncated, has a window longer than 64 bits, reuses a window before one exists, overflows the timestamp, or continues past the padding. The knot count is authoritative: zero padding bits cannot be told apart from short knots.

## 6. S4 Batch envelope (draft v1)

Little-endian, written with `BinaryPrimitives` on spans. All fields below are approved. Items still Proposed are listed in section 8.

Header, 37 bytes:

| Field | Size | Status |
|---|---|---|
| magic `"MS"` | 2 | decided |
| protocol version | 1 | decided |
| algorithm ID | 1 | decided |
| host ID (UUID) | 16 | decided |
| batch ID (UUID v7) | 16 | decided |
| series count | 1 | decided |

Series section, 13 bytes plus stream, repeated `series count` times:

| Field | Size |
|---|---|
| metric kind | 1 |
| epsilon (float32) | 4 |
| raw sample count (N) | 2 |
| knot count (includes anchors and run-start markers) | 2 |
| anchor count | 2 |
| stream length in bytes | 2 |
| Gorilla stream, padded to a byte | stream length |

Algorithm IDs (equal to `telemetry.codec_algorithm.id`):

| ID | Code | Reconstruction | Stream content |
|---|---|---|---|
| 0 | `raw` | none (points are stored as sent) | N points of 16 bytes, baseline endpoint |
| 1 | `swing` | linear | Gorilla |
| 2 | `deadband` | step-hold | Gorilla |
| 3 | `gorilla` | linear | Gorilla without a lossy filter (pass-through, Y = 0) |

Metric kinds (equal to `telemetry.metric_kind.id`):

| ID | Code | Unit |
|---|---|---|
| 1 | `cpu.usage` | percent |
| 2 | `mem.used` | percent |
| 3 | `disk.used` | percent |
| 4 | `net.rx` | bytes per second |
| 5 | `net.tx` | bytes per second |

- UUIDs (host ID, batch ID) are written in RFC 4122 byte order, so the bytes match the text form and the PostgreSQL `uuid` type.
- Raw stream (algorithm 0): N points, each a little-endian `int64` Unix seconds followed by a little-endian `float64`. Knot count equals the raw sample count N, stream length is `16 * N`, epsilon is 0.
- Anchor count (decision A18): the number of knots in the stream that were produced by an anchor flush (section 4). It is at most the knot count, and 0 for the raw algorithm. Only the count travels, not which knots are anchors. The backend stores it in `batch_series.anchor_count`.
- Sample kind (decision A21): the backend writes every transmitted point to `metric_sample` with `kind` 1 (knot) and every point it reconstructs between two knots with `kind` 0 (interpolated). A raw batch therefore holds only `kind` 1. The value 2 (anchor) is defined in `ARCHITECTURE.md` section 5 but is not written while the envelope carries only the count.
- Gorilla streams (algorithms 1 to 3): the knot count is the number of points in the stream and is at least 1. Epsilon is 0 for algorithm 3.
- Sections without knots (decision A20): a series that produced no knot in a flush window has no section in the batch. Its raw sample count moves to the next section of that series, so the raw sample counts of a series add up to its number of samples. A section sealed by the closing flush alone can have a raw sample count of 0. If no series has a knot, no batch is sealed at that flush tick.
- Batch ID is `Guid.CreateVersion7()`: unique across reinstalls and sortable.
- A batch is sealed every flush interval (10 to 30 s). An open Swing segment stays in the filter and its knot travels in a later batch. Delay is bounded by `T_max` plus one flush interval.
- Idle heartbeat (approved): if no batch was sealed for `T_max`, the agent seals a batch with series count 0 (37 bytes) at the next flush tick. Sealed batches leave in order, so this is the same as sent once the outbox drains (decision A27). Anchors normally keep data batches flowing, so this only fires when collectors produce nothing. The backend accepts it and only updates `last_seen_at`. It has no `batch_series` rows, so X queries over `batch_series` exclude it, and `payload_bytes` of such batches is reported separately.
- Fixed overhead for a batch that carries all 5 series: 102 bytes of header and sections, plus up to 80 bytes of first knots. Against level 2 (800 B at 10 s, 2400 B at 30 s) that is up to 22.8 % and 7.6 %. The flush interval is therefore a research parameter.
- Any change to magic, header fields, section layout, or encoding rules needs developer approval and a protocol version bump.

## 7. S5 Outbox and S6 Transport

- Outbox: SQLite file `outbox.db` in the state directory, table `(batch_uid, created_at, body, attempts)`, bounded by `OutboxCapacity` batches (default 20000, about a week at a 30 s flush), oldest dropped first with a logged counter. Dead-lettered batches move to a `dead_letter` table that keeps the last 100. `Outbox: memory` selects an in-memory queue with the same bound. Batches leave in creation order. On shutdown the final batch is sealed and the transport gets up to 5 s to drain.
- Request: `POST /api/agent/batches`, `application/octet-stream`, `Authorization: Bearer <agent token>`, 10 s timeout, one request in flight.
- Raw mode (decision A38): with `Agent:Filter=raw` there is no filter and no encoder. The samples of each flush window are sealed as 16-byte points (algorithm 0, the same envelope as `mock-feed`'s raw host) and the sender routes every body by its algorithm ID: algorithm 0 to `POST /api/agent/batches/raw`, the others to `POST /api/agent/batches`. A non-finite value or a timestamp that did not advance yields no point, as in S1. The idle heartbeat applies unchanged. It exists only as the level 2 baseline of the live traffic run.
- Responses: 202 or 200 delete from outbox (200 also covers a duplicate). 400 dead-letter, never retried. 401 or 403 (`host_mismatch`) stop sending, keep the outbox, require re-enrollment: the agent checks the credential store every 30 s and resumes with the new token. 429, 5xx, timeout: backoff 1 s to 60 s, each delay drawn from the upper half of the current step.
- Byte accounting: B_wire is the HTTP body length stored as `payload_bytes`. HTTP headers and TLS framing are excluded.

## 8. Optimizations and protocol items

| Item | Effect | Note |
|---|---|---|
| Round-in-range Swing knot values (approved for the traffic analysis only, `GOAL.md` decision A14) | Choose the value with the fewest significant mantissa bits inside the allowed interval. The error guarantee is unchanged. Gorilla XOR benefits directly | Could be a separate algorithm ID so both variants are compared on the same traces |
| Cross-batch Gorilla state | Saves the first-knot bytes per stream | Rejected for now: one lost batch would make later batches undecodable |

## 9. Tests per stage

- BitWriter and BitReader round trip: widths 1 to 64, writes crossing byte and word boundaries.
- Gorilla timestamps round trip: D = 0, -63, 64, -64, 65, -255, 256, 257, -2047, 2048, 2049, a one-knot stream, a gap after a restart.
- Gorilla values round trip: equal values, window reuse, new window, sign change, +0.0 and -0.0, NaN, infinities, leading zeros above 31.
- Swing and Deadband error bound: constant, step, ramp, sawtooth, seeded noise for several epsilon values, with the filter's own reconstruction method. Include the Deadband counterexample from section 3.
- Anchor spacing: a 600 s flat signal gives knots exactly 60 s apart, and no two knots of a run are more than 60 s apart on any trace, including samples 2 s apart.
- Gaps and run-start markers: a gap flushes and resets the filter, the next run starts with a repeated knot, the reconstruction has a point at exactly the original timestamps, and any other repeated knot time is rejected.
- Sections without knots: the series is left out of the batch and its raw sample count arrives with its next section.
- End to end: agent encode, backend decode, shared reconstruction, then the epsilon check.
- Envelope: round trip and rejection of bad magic, unknown version, unknown algorithm, truncated section, stream length beyond the body.
- Randomized inputs use fixed seeds.
