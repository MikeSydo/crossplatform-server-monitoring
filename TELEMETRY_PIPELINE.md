# Telemetry pipeline

How the agent turns one sample per second into a small HTTP request, and how the backend turns that request back
into a full chart. This document explains the ideas first and then states the exact rules. The measured results
are in `Result_Log.md`; the system around the pipeline (authentication, endpoints, database) is in
`ARCHITECTURE.md`.

Unmarked statements are decided. Anything marked "Proposed" needs the developer's approval before it is built.
Any change to the bytes on the wire (section 6) needs approval and a new protocol version.

## 1. The idea in one page

The agent reads five metrics once per second: CPU, memory, disk, and network in and out. Sent as they are, that
is 16 bytes per point (an 8-byte time and an 8-byte value), about 7.2 MB per host per day. Most of those bytes
say nothing new: memory stays at 41.2 % for minutes, the clock ticks exactly once per second, and nobody needs
CPU to the fourth decimal place.

The pipeline removes that redundancy in two steps:

1. **A lossy filter decides which points to send.** The user chooses an error bound epsilon, for example 1 %
   of the metric's range. The filter drops every point the backend can redraw to within epsilon, and keeps only
   the "knots" that are needed. The guarantee is strict: no reconstructed point ever differs from the measured
   one by more than epsilon.
2. **A lossless codec (Gorilla) writes the remaining knots in very few bits.** A regular one-second clock costs
   one bit per timestamp instead of 64, and a value close to the previous one costs a few bits instead of 64.

The backend reverses the process: it decodes the knots and redraws every second between them, so the chart in
the UI still has one point per second, each within epsilon of the truth.

On the 30-day dataset this sends 0.86 to 1.85 MB per host per day instead of 7.2 MB (74 to 88 % less), with an
error of at most 1 % of each metric's range.

```text
 agent, per metric                                agent, all metrics             backend
 -----------------------------------------------  -----------------------------  ---------------------------
 S0 sample -> S1 filter -> S2 anchor -> S3 Gorilla  S4 envelope -> S5 outbox -> S6 send  decode -> redraw -> store
   1 Hz        keep knots   one knot     bits        one HTTP body   queue        POST     knots    1 Hz grid
               within eps   per 60 s                 every 30 s
```

Each metric (`cpu.usage`, `mem.used`, `disk.used`, `net.rx`, `net.tx`) has its own filter, anchor rule,
epsilon, and encoder, each with a small fixed-size state. The metrics meet only when a batch is sealed.

| Stage | What goes in and out | State it keeps | Code |
|---|---|---|---|
| S0 Sampling | OS counters to one point per second | previous counters, for rates | `IMetricCollector` (Agent) |
| S1 Lossy filter | a point to zero or one knot | Swing: start point and two slopes. Deadband: last sent value | `ILossyFilter` (Shared) |
| S2 Anchor rule | time since the last knot to "flush now or not" | none | `AnchorPolicy` (Shared) |
| S3 Gorilla | a knot to bits in a per-metric buffer | previous time, delta, value bits, bit window | `GorillaEncoder` (Shared) |
| S4 Envelope | all streams to one HTTP body | none | `BatchAssembler` (Agent), `BatchEnvelopeWriter` (Shared) |
| S5 Outbox | sealed bodies to a queue that survives restarts | SQLite rows or an in-memory ring | Agent |
| S6 Transport | oldest body to an HTTP POST | backoff state | Agent |

## 2. S0 Sampling: one point per second

A 1-second `PeriodicTimer` drives the agent. Each tick gets the whole Unix second as its timestamp, so regular
points are exactly one second apart, which is what makes the timestamps almost free in step S3.

Where the numbers come from:
- **Linux:** CPU % from the change of the `cpu` line in `/proc/stat` between ticks. Memory used % is
  `(MemTotal - MemAvailable) / MemTotal` from `/proc/meminfo`. Network bytes per second from the change of the
  byte counters in `/proc/net/dev` (all interfaces except `lo`) divided by the measured elapsed time. Disk used %
  of the system volume through `DriveInfo`.
- **Windows:** the PDH counters `\Processor(_Total)\% Processor Time`, `\Network Interface(*)\Bytes Received/sec`,
  and `Bytes Sent/sec`, added by their English names so a localized Windows works too. If the legacy Processor
  object is missing, the same counter of `Processor Information` is used. Memory through `GlobalMemoryStatusEx`.

What can go wrong, and what happens then:
- Rate metrics (CPU, network) need two readings, so they produce nothing on the very first tick.
- A counter that goes backwards (a reset) skips one point.
- A collector that throws produces no point for that tick; one that cannot start at all is left out with a
  logged error. The other metrics keep flowing either way.
- A tick can be missed (the machine was busy). The filter then sees two points 2 s apart. That is a **missed
  tick**, not a gap: the backend still joins the points around it and redraws the missing second. A pause longer
  than 2 s is a **gap**: the filter starts over, and the backend never draws a line across it (section 3).

The sampling code reads into a reused buffer and parses spans: no strings and no LINQ on the hot path.

## 3. S1 The lossy filter: which points to send

### The contract

For every measured point, the value the backend redraws differs from it by at most epsilon:
`|v(t) - v_hat(t)| <= epsilon`. The tests check this on every filter and many signal shapes, using the same
reconstruction code as the backend.

### Two filters

**Swing** describes the signal as straight segments. It keeps a "corridor" of every line that passes within
epsilon of all points of the current segment. While new points still fit some line in the corridor, nothing is
sent. When a point falls outside, the segment ends: a knot is sent, and a new segment starts from it. The backend
draws straight lines between knots. Swing is very good at slow trends, such as memory that grows slowly.

**Deadband** describes the signal as steps. It sends a point only when the value has moved more than epsilon away
from the last value it sent. The backend holds each value until the next knot. Deadband is simpler and reacts to a
jump immediately (section 4 explains why Swing can be slower).

**Pass-through** keeps every point. It exists to measure Gorilla alone (baseline level 3, error 0).

| Filter | What a knot is | How the backend redraws | State |
|---|---|---|---|
| Swing | a point on the fitted line, not a measured point | straight lines between knots | about 48 bytes |
| Deadband | a measured point that moved more than epsilon | hold the value until the next knot | about 16 bytes |
| Pass-through | every point | lines between knots (exact) | none |

Example with epsilon 1 and CPU values 40, 40.3, 40.8, 41.5, 45: Deadband sends 40 and 41.5 and 45; the backend
shows 40, 40, 40, 41.5, 45. Every shown value is within 1 of the truth.

### Rules

- **The algorithm ID decides how to redraw.** Lines are wrong for Deadband: with epsilon 1 and points 10, 10, 10,
  10, 20 the knots are (0, 10) and (4, 20); a line would show 17.5 at t = 3, where the truth is 10.
- **One reconstruction implementation**, `SignalReconstructor` in `Monitoring.Shared`, is used by the backend and
  by the tests.
- **How Swing closes a segment:** when a point leaves the corridor, the closing knot sits at the time of the
  previous point, with a value inside the corridor (the implementation takes the middle slope). It also starts the
  next segment.
- **Gaps:** if two points are more than 2 s apart, the filter closes its segment, resets, and starts again. The
  backend does not draw across the gap. A missed tick (exactly 2 s) is not a gap.
- **Run-start marker**: the knots of one segment can be up to 60 s apart, so the spacing alone
  cannot show where a gap was. The first knot of every run (agent start, first point after a gap) is therefore
  written twice, with the same time and value. The backend stores it once and does not join it to the knot before
  it. Any other repeated or decreasing knot time is rejected.
- **No line longer than 60 s:** the backend never joins two knots more than `T_max` (60 s) apart. The anchor rule
  (section 4) makes sure this never cuts a run, and it limits one knot to at most 59 redrawn points.
- **Epsilon travels as a float32.** The filter uses that float32 value, so the guarantee holds for the exact
  epsilon the backend stores.
- **Interface:** `bool TryAdd(in MetricPoint sample, out MetricPoint knot)`, `bool TryFlush(out MetricPoint knot)`,
  `void Reset()`, plus `Epsilon` and `Algorithm`.

## 4. S2 The anchor rule: at least one knot per minute

On a perfectly flat signal the filter would never send anything. The backend could not tell "nothing changed"
from "the agent died", and the last segment could never be drawn. So a knot must leave the agent at least every
`T_max = 60 s`.

The anchor is a flush of the filter, not a copy of the latest measured point:
- **Swing** closes the open segment at the latest point with a value inside the corridor and starts the next
  segment from it. Sending the raw point instead could break epsilon for earlier points of the segment.
- **Deadband** repeats the last sent value at the current time. That is exact for steps and costs one bit in
  Gorilla.

Details:
- A missed tick can jump over the 60 s mark. If the next point is more than 60 s after the last knot, the flush
  happens at the previous point first, so two knots of a run are never more than 60 s apart.
- The cost is at most one extra knot per metric per minute. Anchors are counted in `anchor_count`. A flush before
  a gap or at shutdown is not an anchor.
- Because knots of a run are 1 to 60 s apart, the change of the time step (delta-of-delta, section 5) always stays
  within [-60, 60] and fits the 9-bit timestamp class.

**What this means for the UI.** A batch leaves every flush interval (30 s), and Swing sends a knot only when a
segment ends or the anchor fires. So the newest point on a chart can be up to `T_max` plus one flush interval old,
about 90 s. Deadband sends a jump at once, so a sudden change shows up within one flush interval. On a flat signal
both wait for the anchor. None of this changes the error bound.

## 5. S3 Gorilla: the remaining knots in very few bits

Gorilla is the lossless encoding described by Pelkonen et al. (VLDB 2015) for Facebook's monitoring. It codes
timestamps and values separately and relies on two facts about metrics: points arrive at a steady rhythm, and a
value is usually close to the previous one.

Unlike the paper, every metric starts a fresh, self-contained stream in every batch, so a lost or rejected batch
never breaks the next one. The first knot of a stream is therefore written in full.

**Timestamps.** Instead of the time, the encoder writes how much the step between knots changed (the
delta-of-delta D). With a steady rhythm D is 0 and costs a single bit. The first delta is coded against 0.

| D | Prefix | Payload bits | Total bits |
|---|---|---|---|
| first knot | none | 64 | 64 |
| 0 | `0` | 0 | 1 |
| [-63, 64] | `10` | 7 | 9 |
| [-255, 256] | `110` | 9 | 12 |
| [-2047, 2048] | `1110` | 12 | 16 |
| other | `1111` | 32 | 36 |

**Values.** The encoder XORs the bits of the value with the bits of the previous value. Close values share most
of their bits, so the XOR is mostly zeros, and only the "meaningful" middle part is written.

| Case | Control bits | Total bits |
|---|---|---|
| first knot | none, the raw 64-bit double | 64 |
| same value (XOR = 0) | `0` | 1 |
| meaningful bits fit the previous window | `10` + bits | 2 + window |
| a new window | `11` + 5-bit leading zeros + 6-bit length + bits | 13 + meaningful bits |

Exact rules:
- Leading zeros are capped at 31. A meaningful length of 64 is stored as 0.
- Bits are written most significant first; the last byte is padded with zero bits.
- The first knot is the time as a 64-bit two's complement integer followed by the IEEE 754 bits of the value.
- The payloads of the `10`, `110`, and `1110` classes are offset-binary: D minus the lower bound of the range
  (D + 63, D + 255, D + 2047). The `1111` class carries D as a 32-bit two's complement integer. The encoder refuses
  a knot whose D does not fit 32 bits.
- Bit tools: `BitOperations.LeadingZeroCount`, `TrailingZeroCount`, `BitConverter.DoubleToUInt64Bits`.
- The encoder state is a plain struct kept between appends. `BitWriter` is a `ref struct` created over the rented
  buffer for each append, because a `ref struct` cannot be a field.
- The worst case is 36 + 77 = 113 bits per knot. With one knot per second and a 30 s flush a stream needs at most
  about 426 bytes, so a 1 KiB buffer from `ArrayPool<byte>.Shared` never grows. A longer stream (only the mock
  feeder with a long flush) moves to a larger rented buffer.
- Decoding needs the knot count from the section header, because zero padding bits cannot be told apart from
  short knots. The decoder rejects a stream that is truncated, has a window longer than 64 bits, reuses a window
  before one exists, overflows the timestamp, or continues past the padding.

## 6. S4 The batch envelope: one HTTP body every flush interval

Every flush interval (10 to 30 s) the agent packs the streams of all metrics into one binary body: a fixed
header, then one section per metric. Everything is little-endian and written with `BinaryPrimitives` on spans.
This layout is protocol version 1.

**Header, 37 bytes:**

| Field | Size |
|---|---|
| magic `"MS"` | 2 |
| protocol version | 1 |
| algorithm ID | 1 |
| host ID (UUID) | 16 |
| batch ID (UUID v7) | 16 |
| series count | 1 |

**Section, 13 bytes plus the stream, once per metric in the batch:**

| Field | Size |
|---|---|
| metric kind | 1 |
| epsilon (float32) | 4 |
| raw sample count N (points the agent measured) | 2 |
| knot count (anchors and run-start markers included) | 2 |
| anchor count | 2 |
| stream length in bytes | 2 |
| Gorilla stream, padded to a byte | stream length |

**Algorithm IDs** (equal to `telemetry.codec_algorithm.id`):

| ID | Code | How the backend redraws | Stream |
|---|---|---|---|
| 0 | `raw` | nothing to redraw, points are stored as sent | N points of 16 bytes (baseline level 2) |
| 1 | `swing` | lines | Gorilla |
| 2 | `deadband` | steps | Gorilla |
| 3 | `gorilla` | lines | Gorilla without a filter (level 3, error 0) |

**Metric kinds** (equal to `telemetry.metric_kind.id`):

| ID | Code | Unit |
|---|---|---|
| 1 | `cpu.usage` | percent |
| 2 | `mem.used` | percent |
| 3 | `disk.used` | percent |
| 4 | `net.rx` | bytes per second |
| 5 | `net.tx` | bytes per second |

Rules:
- **UUIDs** (host ID, batch ID) are written in RFC 4122 byte order, so the bytes match the text form and the
  PostgreSQL `uuid` type. The batch ID is `Guid.CreateVersion7()`: unique across reinstalls and sortable by time.
- **Raw stream** (algorithm 0): N points, each a little-endian `int64` Unix second followed by a little-endian
  `float64`. The knot count equals N, the stream length is `16 * N`, and epsilon is 0.
- **Anchor count**: how many knots of the stream came from an anchor flush. It is at most the knot
  count and 0 for raw. Only the count travels; the backend stores it in `batch_series.anchor_count`.
- **Sample kind**: the backend stores every received point with `kind` 1 (knot) and every point it
  redraws between knots with `kind` 0 (interpolated). A raw batch holds only `kind` 1. The value 2 (anchor) is
  defined in `ARCHITECTURE.md` section 5 but is not written, because only the count of anchors travels.
- **Gorilla streams** (algorithms 1 to 3) hold at least one knot. Epsilon is 0 for algorithm 3.
- **Metrics without knots**: a metric that produced no knot in a flush window has no section in
  that batch. Its raw sample count moves to its next section, so the counts of a metric still add up to all its
  points. A section sealed only by the closing flush can have a raw count of 0. If no metric has a knot, no batch
  is sealed at that flush tick.
- **Open segments wait:** an unfinished Swing segment stays in the filter, and its knot travels in a later batch.
  The delay is at most `T_max` plus one flush interval.
- **Idle heartbeat:** if no batch was sealed for `T_max`, the agent seals an empty batch (series count 0, 37
  bytes) at the next flush tick. Anchors normally keep data flowing, so this only happens when
  the collectors produce nothing. The backend accepts it and only updates `last_seen_at`. It has no `batch_series`
  rows, so traffic queries leave it out and report its bytes separately.
- **Why the flush interval matters:** a batch with all 5 metrics carries 102 bytes of header and sections plus up
  to 80 bytes of first knots. Against the raw baseline (800 bytes at 10 s, 2400 bytes at 30 s) that is up to
  22.8 % and 7.6 %. A longer flush therefore saves more, and the flush interval is a research parameter.

## 7. S5 Outbox and S6 Transport: getting the body to the backend

**Outbox.** Every sealed body goes into a queue first, so nothing is lost while the network or the backend is
down:
- By default the queue is the SQLite file `outbox.db` in the state directory, table
  `(batch_uid, created_at, body, attempts)`. `Outbox: memory` keeps it in memory instead, with the same limit.
- It holds at most `OutboxCapacity` batches (default 20000, about a week at a 30 s flush). When full, the oldest
  batch is dropped and counted in the log.
- Batches leave in the order they were sealed. Rejected batches move to a `dead_letter` table that keeps the
  last 100.
- On shutdown the agent seals the final batch and gives the transport up to 5 s to send what is queued.

**Request.** `POST /api/agent/batches`, `Content-Type: application/octet-stream`,
`Authorization: Bearer <agent token>`, 10 s timeout, one request at a time.

**What each response means:**

| Response | What the agent does |
|---|---|
| 202 or 200 | delete the batch from the outbox (200 also covers a duplicate batch ID) |
| 400 | move it to the dead letters, never retry |
| 401, or 403 `host_mismatch` | stop sending and keep the outbox; check the credential store every 30 s and resume with the new token after re-enrollment |
| 429, 5xx, timeout | retry with backoff from 1 s to 60 s, each delay drawn from the upper half of the current step |

**Raw mode**: with `Agent:Filter=raw` there is no filter and no Gorilla. Each flush window is sealed
as 16-byte points (algorithm 0), and the sender routes every body by its algorithm ID: algorithm 0 to
`POST /api/agent/batches/raw`, everything else to `POST /api/agent/batches`. A non-finite value or a timestamp
that did not advance yields no point, as in S1, and the idle heartbeat works the same. Raw mode exists only as the
level 2 baseline of the live traffic run.

**Byte accounting.** The traffic the research measures is the HTTP body length, stored as `payload_bytes`. HTTP
headers and TLS framing are not counted.

## 8. On the backend: redrawing the signal

The ingest flow itself is in `ARCHITECTURE.md` section 4.3. For the pipeline it matters how the backend turns
knots back into one point per second:
- It decodes each stream and joins its first knot to the last stored knot of that metric, so lines continue
  across batches.
- It redraws every whole second between joined knots with the rule of the algorithm ID (lines or steps) and
  stores those points as `kind` 0.
- It never joins knots across a run-start marker or more than 60 s apart, so a gap stays a gap on the chart.
- A missed tick is redrawn like any other second. Such a point has no measurement to compare with; analysis tools
  count it as "filled", not as an error. Because it lies on the line of the segment, it can fall outside the
  physical range of the metric (for example a slightly negative network rate next to zero).

## 9. Optimizations and protocol items

| Item | Effect | Status |
|---|---|---|
| Round-in-range Swing knot values | Choose the value with the fewest significant mantissa bits inside the allowed interval. The error guarantee is unchanged, and Gorilla's XOR benefits directly | Approved for the traffic analysis only, as a separate algorithm ID so both variants can be compared on the same traces |
| Gorilla state across batches | Saves the full first knot of every stream | Rejected for now: one lost batch would make every later batch undecodable |

## 10. What the tests prove

- `BitWriter` and `BitReader` round trip: widths 1 to 64, writes that cross byte and word boundaries.
- Gorilla timestamps round trip: D = 0, -63, 64, -64, 65, -255, 256, 257, -2047, 2048, 2049, a one-knot stream,
  and a gap after a restart.
- Gorilla values round trip: equal values, window reuse, a new window, a sign change, +0.0 and -0.0, NaN,
  infinities, and leading zeros above 31.
- Swing and Deadband error bound: constant, step, ramp, sawtooth, and seeded noise for several epsilon values,
  each redrawn with the filter's own method, including the Deadband counterexample from section 3.
- Anchor spacing: a 600 s flat signal gives knots exactly 60 s apart, and no two knots of a run are more than
  60 s apart on any trace, including points 2 s apart.
- Gaps and run-start markers: a gap flushes and resets the filter, the next run starts with a repeated knot, the
  reconstruction has a point at exactly the original timestamps, and any other repeated knot time is rejected.
- Metrics without knots: the metric is left out of the batch, and its raw count arrives with its next section.
- End to end: agent encoding, backend decoding, shared reconstruction, then the epsilon check.
- Envelope: round trip, and rejection of a bad magic, an unknown version, an unknown algorithm, a truncated
  section, and a stream length beyond the body.
- Randomized inputs always use fixed seeds.
