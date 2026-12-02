using Monitoring.Agent.Collectors;
using Monitoring.Agent.Outbox;
using Monitoring.Shared.Filters;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Agent.Pipeline;

/// <summary>
/// The agent pipeline without timers: <see cref="Tick"/> runs stage S0 into one <see cref="SeriesPipeline"/>
/// per metric kind (S1 to S3), and <see cref="Flush"/> seals the streams (S4) into the outbox (S5).
/// The worker calls them from its 1 s timer, tests call them with simulated time. With the raw
/// algorithm (decision A38) there is no filter and no encoder: the samples of a flush window are sealed
/// as 16-byte points, baseline level 2.
/// </summary>
public sealed class AgentPipeline : IDisposable
{
    // Room for the samples of one collector call. Collectors produce one or two.
    private const int MaxSamplesPerCollector = 8;

    // A failing collector is logged on its first failure and then every this many ticks.
    private const int FailureLogInterval = 300;

    private static readonly MetricKind[] Kinds =
        [MetricKind.CpuUsage, MetricKind.MemUsed, MetricKind.DiskUsed, MetricKind.NetRx, MetricKind.NetTx];

    private readonly Guid _hostId;
    private readonly AlgorithmId _algorithm;
    private readonly IReadOnlyList<IMetricCollector> _collectors;
    private readonly IOutbox _outbox;
    private readonly TraceRecorder? _trace;
    private readonly ILogger _logger;
    private readonly SeriesPipeline[] _series;
    private readonly RawSeries[]? _raw;
    private readonly int[] _failures;
    private long _lastSealTime;
    private bool _started;
    private long _droppedBatches;

    public AgentPipeline(
        Guid hostId,
        AlgorithmId algorithm,
        Func<MetricKind, float> epsilonFor,
        IReadOnlyList<IMetricCollector> collectors,
        IOutbox outbox,
        TraceRecorder? trace,
        ILogger logger)
    {
        if (collectors.Any(c => c.MaxSamples > MaxSamplesPerCollector))
        {
            throw new ArgumentException($"A collector may write at most {MaxSamplesPerCollector} samples per call.", nameof(collectors));
        }

        _hostId = hostId;
        _algorithm = algorithm;
        _collectors = collectors;
        _outbox = outbox;
        _trace = trace;
        _logger = logger;
        _failures = new int[collectors.Count];

        if (algorithm == AlgorithmId.Raw)
        {
            _series = [];
            _raw = Kinds.Select(kind => new RawSeries(kind)).ToArray();
            return;
        }

        // Each series owns its filter, epsilon, anchor policy, and encoder (TELEMETRY_PIPELINE.md section 1).
        _series = Kinds.Select(kind => new SeriesPipeline(kind, FilterFactory.Create(algorithm, epsilonFor(kind)))).ToArray();
    }

    /// <summary>Collects one sample per series at <paramref name="timestamp"/> (whole Unix seconds). A failing collector yields no sample, which the filters see as a gap.</summary>
    public void Tick(long timestamp)
    {
        if (!_started)
        {
            _lastSealTime = timestamp;
            _started = true;
        }

        Span<CollectedSample> samples = stackalloc CollectedSample[MaxSamplesPerCollector];
        for (var i = 0; i < _collectors.Count; i++)
        {
            int count;
            try
            {
                count = _collectors[i].Collect(samples);
            }
            catch (Exception exception)
            {
                if (_failures[i]++ % FailureLogInterval == 0)
                {
                    _logger.LogWarning(exception, "Collector {Collector} failed ({Failures} consecutive failures).",
                        _collectors[i].GetType().Name, _failures[i]);
                }

                continue;
            }

            if (_failures[i] > 0)
            {
                _logger.LogInformation("Collector {Collector} recovered after {Failures} failures.", _collectors[i].GetType().Name, _failures[i]);
                _failures[i] = 0;
            }

            foreach (var sample in samples[..count])
            {
                var index = (int)sample.Kind - 1;
                if ((uint)index >= (uint)Kinds.Length)
                {
                    continue;
                }

                if (_raw is not null)
                {
                    _raw[index].Add(new MetricPoint(timestamp, sample.Value));
                }
                else
                {
                    _series[index].Add(new MetricPoint(timestamp, sample.Value));
                }

                _trace?.Record(sample.Kind, timestamp, sample.Value);
            }
        }
    }

    /// <summary>
    /// Seals the current streams into the outbox. If no series has a knot, nothing is sealed, unless no
    /// batch was sealed for T_max: then an empty heartbeat batch is sealed (decision A12). Returns true
    /// when a batch was enqueued.
    /// </summary>
    public bool Flush(long timestamp)
    {
        _trace?.Flush();
        var body = _raw is null
            ? BatchAssembler.Seal(_algorithm, _hostId, Guid.CreateVersion7(), _series)
            : SealRaw();
        if (body is null && _started && timestamp - _lastSealTime >= AnchorPolicy.TMaxSeconds)
        {
            body = BatchAssembler.SealEmpty(_algorithm, _hostId, Guid.CreateVersion7());
        }

        if (body is null)
        {
            return false;
        }

        var dropped = _outbox.Enqueue(body);
        if (dropped > 0)
        {
            _droppedBatches += dropped;
            _logger.LogWarning("The outbox is full: dropped {Dropped} oldest batches, {Total} since start.", dropped, _droppedBatches);
        }

        _lastSealTime = timestamp;
        return true;
    }

    /// <summary>Closes every open segment at its latest sample and seals the final batch, for shutdown.</summary>
    public void Complete(long timestamp)
    {
        foreach (var series in _series)
        {
            series.Complete();
        }

        Flush(timestamp);
    }

    private byte[]? SealRaw()
    {
        var raw = _raw!;
        if (raw.All(series => series.Points.Count == 0))
        {
            return null;
        }

        var window = raw.Select(series => (series.Kind, new ReadOnlyMemory<MetricPoint>([.. series.Points]))).ToArray();
        foreach (var series in raw)
        {
            series.Points.Clear();
        }

        return RawBatchAssembler.Build(_hostId, Guid.CreateVersion7(), window);
    }

    public void Dispose()
    {
        foreach (var series in _series)
        {
            series.Dispose();
        }
    }
}

/// <summary>The samples of one series in the current flush window, for the raw algorithm.</summary>
internal sealed class RawSeries(MetricKind kind)
{
    // Room for a 30 s flush, so the list normally never grows.
    public List<MetricPoint> Points { get; } = new(64);

    public MetricKind Kind { get; } = kind;

    private long _lastTimestamp = long.MinValue;

    /// <summary>Same rule as <see cref="SeriesPipeline.Add"/>: a value the backend would reject, or a clock that did not advance, yields no sample.</summary>
    public void Add(in MetricPoint sample)
    {
        if (!double.IsFinite(sample.Value) || sample.Timestamp <= _lastTimestamp)
        {
            return;
        }

        Points.Add(sample);
        _lastTimestamp = sample.Timestamp;
    }
}
