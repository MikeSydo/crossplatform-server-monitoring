using Monitoring.Agent.Pipeline;
using Monitoring.Shared.Filters;
using Monitoring.Shared.Gorilla;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;
using Monitoring.Shared.Reconstruction;

namespace Monitoring.Agent.Mock;

/// <summary>One replay configuration. <see cref="EpsilonPercent"/> is null when the epsilons were given in metric units.</summary>
public sealed record ReplayConfig(AlgorithmId Algorithm, int FlushSeconds, double? EpsilonPercent, MockEpsilons Epsilons);

/// <summary>Counters and reconstruction error of one series under one configuration.</summary>
public sealed record ReplaySeriesResult(
    MetricKind Kind,
    float Epsilon,
    long RawPoints,
    long Knots,
    long Anchors,
    long Sections,
    long StreamBytes,
    double ErrorMax,
    double ErrorSum,
    double ErrorSumOfSquares,
    long Compared,
    long Missing,
    long Extra,
    long Filled = 0);

public sealed record ReplayResult(ReplayConfig Config, long Batches, long BodyBytes, IReadOnlyList<ReplaySeriesResult> Series);

/// <summary>
/// Offline replay (decision A39): runs a recorded or generated trace through the agent's own
/// stages (<see cref="SeriesPipeline"/>, <see cref="BatchAssembler"/>, <see cref="RawBatchAssembler"/>) in
/// flush windows, as <c>mock-feed</c> does, but without a backend. Every sealed stream is decoded and
/// reconstructed with <see cref="SignalReconstructor"/>, the implementation the backend uses, and the
/// reconstruction is compared with the trace point for point.
/// </summary>
public static class TraceReplay
{
    public static ReplayResult Run(ReplayConfig config, IReadOnlyList<(MetricKind Kind, MetricPoint[] Points)> traces, long? windowStart = null)
    {
        var (start, duration) = WindowSpan(traces, windowStart);
        return config.Algorithm == AlgorithmId.Raw
            ? RunRaw(config, traces, start, duration)
            : RunFiltered(config, traces, start, duration);
    }

    /// <summary>Start and length of the windows: from the first sample (or <paramref name="windowStart"/>) to the last.</summary>
    public static (long Start, int Duration) WindowSpan(IReadOnlyList<(MetricKind Kind, MetricPoint[] Points)> traces, long? windowStart = null)
    {
        var present = traces.Where(t => t.Points.Length > 0).ToArray();
        if (present.Length == 0)
        {
            return (windowStart ?? 0, 0);
        }

        var start = windowStart ?? present.Min(t => t.Points[0].Timestamp);
        var end = present.Max(t => t.Points[^1].Timestamp) + 1;
        return (start, checked((int)Math.Max(0, end - start)));
    }

    private static ReplayResult RunFiltered(
        ReplayConfig config, IReadOnlyList<(MetricKind Kind, MetricPoint[] Points)> traces, long start, int duration)
    {
        var pipelines = traces
            .Select(t => new SeriesPipeline(t.Kind, FilterFactory.Create(config.Algorithm, config.Epsilons.For(t.Kind))))
            .ToArray();
        var totals = traces.Select(t => new SeriesTotals(t.Points)).ToArray();
        var reconstructed = new List<ReconstructedSample>();
        var cursors = new int[traces.Count];
        long batches = 0, bodyBytes = 0;

        try
        {
            for (var offset = 0; offset < duration; offset += config.FlushSeconds)
            {
                var windowEnd = start + offset + config.FlushSeconds;
                var isLast = offset + config.FlushSeconds >= duration;
                for (var i = 0; i < traces.Count; i++)
                {
                    var trace = traces[i].Points;
                    while (cursors[i] < trace.Length && trace[cursors[i]].Timestamp < windowEnd)
                    {
                        pipelines[i].Add(trace[cursors[i]++]);
                    }

                    if (isLast)
                    {
                        pipelines[i].Complete();
                    }

                    if (pipelines[i].HasKnots)
                    {
                        totals[i].AddStream(config.Algorithm, pipelines[i], reconstructed);
                    }
                }

                // Seal starts a new stream in every pipeline, so the streams are read above first.
                var body = BatchAssembler.Seal(config.Algorithm, Guid.Empty, Guid.Empty, pipelines);
                if (body is not null)
                {
                    batches++;
                    bodyBytes += body.Length;
                }
            }
        }
        finally
        {
            foreach (var pipeline in pipelines)
            {
                pipeline.Dispose();
            }
        }

        var series = traces.Select((t, i) => totals[i].ToResult(t.Kind, pipelines[i].Section.Epsilon)).ToArray();
        return new ReplayResult(config, batches, bodyBytes, series);
    }

    // Baseline level 2: the same windows sealed as 16-byte points, sized like RawBatchAssembler.Build.
    private static ReplayResult RunRaw(
        ReplayConfig config, IReadOnlyList<(MetricKind Kind, MetricPoint[] Points)> traces, long start, int duration)
    {
        if (config.FlushSeconds > RawBatchAssembler.MaxPointsPerSeries)
        {
            throw new ArgumentException($"A raw window holds at most {RawBatchAssembler.MaxPointsPerSeries} points per series.");
        }

        var cursors = new int[traces.Count];
        var sections = new long[traces.Count];
        long batches = 0, bodyBytes = 0;
        for (var offset = 0; offset < duration; offset += config.FlushSeconds)
        {
            var windowEnd = start + offset + config.FlushSeconds;
            long windowBytes = ProtocolConstants.HeaderSize;
            var present = false;
            for (var i = 0; i < traces.Count; i++)
            {
                var first = cursors[i];
                var trace = traces[i].Points;
                while (cursors[i] < trace.Length && trace[cursors[i]].Timestamp < windowEnd)
                {
                    cursors[i]++;
                }

                var count = cursors[i] - first;
                if (count > 0)
                {
                    present = true;
                    sections[i]++;
                    windowBytes += ProtocolConstants.SeriesSectionSize + count * ProtocolConstants.RawPointSize;
                }
            }

            if (present)
            {
                batches++;
                bodyBytes += windowBytes;
            }
        }

        var series = traces.Select((t, i) => new ReplaySeriesResult(
            t.Kind, 0f, t.Points.Length, t.Points.Length, 0, sections[i], (long)t.Points.Length * ProtocolConstants.RawPointSize,
            0, 0, 0, t.Points.Length, 0, 0)).ToArray();
        return new ReplayResult(config, batches, bodyBytes, series);
    }

    /// <summary>Counters of one series and the comparison of its reconstruction with the trace.</summary>
    private sealed class SeriesTotals(MetricPoint[] trace)
    {
        private MetricPoint? _lastKnot;
        private int _cursor;
        private long _rawPoints, _knots, _anchors, _sections, _streamBytes, _compared, _missing, _extra, _filled;
        private double _errorMax, _errorSum, _errorSumOfSquares;

        public void AddStream(AlgorithmId algorithm, SeriesPipeline pipeline, List<ReconstructedSample> reconstructed)
        {
            var section = pipeline.Section;
            _rawPoints += section.RawCount;
            _knots += section.KnotCount;
            _anchors += section.AnchorCount;
            _sections++;
            _streamBytes += section.StreamLength;

            var knots = new MetricPoint[section.KnotCount];
            if (!GorillaDecoder.TryDecode(pipeline.Stream, knots))
            {
                throw new InvalidOperationException($"The {pipeline.Kind} stream does not decode.");
            }

            reconstructed.Clear();
            var error = SignalReconstructor.TryExpand(algorithm, _lastKnot, knots, reconstructed);
            if (error != ReconstructionError.None)
            {
                throw new InvalidOperationException($"The {pipeline.Kind} stream does not reconstruct: {error}.");
            }

            _lastKnot = knots[^1];
            Compare(reconstructed);
        }

        public ReplaySeriesResult ToResult(MetricKind kind, float epsilon) => new(
            kind, epsilon, _rawPoints, _knots, _anchors, _sections, _streamBytes,
            _errorMax, _errorSum, _errorSumOfSquares, _compared, _missing + (trace.Length - _cursor), _extra, _filled);

        // Both sequences increase, so one pass matches every reconstructed point with the trace point of the same second.
        private void Compare(List<ReconstructedSample> reconstructed)
        {
            foreach (var sample in reconstructed)
            {
                while (_cursor < trace.Length && trace[_cursor].Timestamp < sample.Timestamp)
                {
                    _missing++;
                    _cursor++;
                }

                if (_cursor < trace.Length && trace[_cursor].Timestamp == sample.Timestamp)
                {
                    var error = Math.Abs(trace[_cursor].Value - sample.Value);
                    _errorMax = Math.Max(_errorMax, error);
                    _errorSum += error;
                    _errorSumOfSquares += error * error;
                    _compared++;
                    _cursor++;
                }
                else if (InsideMissedTick())
                {
                    // A missed tick is not a gap, so the reconstruction fills that second; there is no sample to compare with.
                    _filled++;
                }
                else
                {
                    _extra++;
                }
            }
        }

        // The cursor stands on the first trace point after the timestamp.
        private bool InsideMissedTick() =>
            _cursor > 0 && _cursor < trace.Length && !AnchorPolicy.IsGap(trace[_cursor - 1].Timestamp, trace[_cursor].Timestamp);
    }
}
