using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Agent.Collectors;
using Monitoring.Agent.Outbox;
using Monitoring.Agent.Pipeline;
using Monitoring.Shared.Gorilla;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;
using Monitoring.Shared.Reconstruction;

namespace Monitoring.Tests.Unit.Agent;

/// <summary>The timer-free agent pipeline: routing, flushing, idle heartbeat, and trace recording (tasks 2.4, 2.5, 2.10).</summary>
public class AgentPipelineTests
{
    private const long Start = 1_760_000_000;
    private const int Flush = 30;
    private static readonly Guid HostId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private sealed class FakeCollector(Func<long, CollectedSample[]> produce) : IMetricCollector
    {
        private long _call;

        public int MaxSamples => 5;

        public bool Fail { get; set; }

        public int Collect(Span<CollectedSample> destination)
        {
            var call = _call++;
            if (Fail)
            {
                throw new IOException("The source is not available.");
            }

            var samples = produce(call);
            samples.CopyTo(destination);
            return samples.Length;
        }

        public void Dispose()
        {
        }
    }

    private static CollectedSample[] AllKinds(double value) =>
        [new(MetricKind.CpuUsage, value), new(MetricKind.MemUsed, value), new(MetricKind.DiskUsed, value),
         new(MetricKind.NetRx, value), new(MetricKind.NetTx, value)];

    private static AgentPipeline Create(IMetricCollector collector, IOutbox outbox, TraceRecorder? trace = null) =>
        new(HostId, AlgorithmId.Swing, _ => 0.5f, [collector], outbox, trace, NullLogger.Instance);

    /// <summary>Ticks from Start for <paramref name="seconds"/> seconds with a flush every 30 s, like the worker.</summary>
    private static void Run(AgentPipeline pipeline, int seconds, int from = 0)
    {
        for (var t = from; t < from + seconds; t++)
        {
            pipeline.Tick(Start + t);
            if (t > 0 && t % Flush == 0)
            {
                pipeline.Flush(Start + t);
            }
        }
    }

    private static List<byte[]> Drain(IOutbox outbox)
    {
        var bodies = new List<byte[]>();
        while (outbox.TryPeekOldest(out var entry))
        {
            bodies.Add(entry.Body);
            outbox.Remove(entry.Id);
        }

        return bodies;
    }

    [Fact]
    public void FailingCollectors_SendAnEmptyHeartbeat_EveryTMax()
    {
        using var outbox = new InMemoryOutbox(100);
        var collector = new FakeCollector(_ => []) { Fail = true };
        using var pipeline = Create(collector, outbox);

        Run(pipeline, 241);

        // Flush ticks at 30, 60, ..., 240. Nothing was sealed since the start, so 60, 120, 180, 240 carry a heartbeat.
        var bodies = Drain(outbox);
        Assert.Equal(4, bodies.Count);
        Assert.All(bodies, body =>
        {
            Assert.Equal(ProtocolConstants.HeaderSize, body.Length);
            Assert.Equal(EnvelopeError.None, BatchHeader.TryRead(body, out var header));
            Assert.Equal(0, header.SeriesCount);
            Assert.Equal(HostId, header.HostId);
        });
    }

    [Fact]
    public void FlatSignal_KeepsDataBatchesFlowing_WithoutHeartbeats()
    {
        using var outbox = new InMemoryOutbox(100);
        using var pipeline = Create(new FakeCollector(_ => AllKinds(42)), outbox);

        Run(pipeline, 600);

        // Anchors give every series a knot at least every 60 s, so no flush window of 60 s is empty.
        var bodies = Drain(outbox);
        Assert.NotEmpty(bodies);
        Assert.All(bodies, body =>
        {
            Assert.Equal(EnvelopeError.None, BatchHeader.TryRead(body, out var header));
            Assert.True(header.SeriesCount > 0);
        });
    }

    [Fact]
    public void CollectorOutage_IsAGap_AndTheSignalIsReconstructedWithinEpsilon()
    {
        using var outbox = new InMemoryOutbox(1000);
        var collector = new FakeCollector(call => [new(MetricKind.CpuUsage, 20 + Math.Sin(call / 10.0) * 5)]);
        using var pipeline = Create(collector, outbox);

        Run(pipeline, 300);
        collector.Fail = true;
        Run(pipeline, 20, from: 300);
        collector.Fail = false;
        Run(pipeline, 300, from: 320);
        pipeline.Complete(Start + 619);

        var knots = new List<MetricPoint>();
        var reconstructed = new List<ReconstructedSample>();
        MetricPoint? previous = null;
        foreach (var body in Drain(outbox))
        {
            Assert.Equal(EnvelopeError.None, BatchEnvelopeReader.TryCreate(body, out var reader));
            while (reader.HasNext)
            {
                Assert.Equal(EnvelopeError.None, reader.TryReadNext(out var section, out var stream));
                var decoded = new MetricPoint[section.KnotCount];
                Assert.True(GorillaDecoder.TryDecode(stream, decoded));
                Assert.Equal(ReconstructionError.None, SignalReconstructor.TryExpand(AlgorithmId.Swing, previous, decoded, reconstructed));
                previous = decoded[^1];
                knots.AddRange(decoded);
            }
        }

        // Nothing is invented inside the outage: no reconstructed point between seconds 300 and 319.
        Assert.DoesNotContain(reconstructed, s => s.Timestamp >= Start + 300 && s.Timestamp < Start + 320);
        Assert.Equal(600, reconstructed.Count);
        foreach (var sample in reconstructed)
        {
            var call = sample.Timestamp - Start;
            var expected = 20 + Math.Sin(call / 10.0) * 5;
            Assert.True(Math.Abs(sample.Value - expected) <= 0.5 + 1e-9, $"Error above epsilon at {call}.");
        }
    }

    [Fact]
    public void TraceRecorder_WritesEveryRawSample_InTheMockExportFormat()
    {
        var path = Path.Combine(Path.GetTempPath(), $"agent-trace-{Guid.NewGuid():N}.csv");
        try
        {
            using (var outbox = new InMemoryOutbox(100))
            using (var trace = new TraceRecorder(path))
            using (var pipeline = Create(new FakeCollector(call => [new(MetricKind.NetRx, call * 0.1)]), outbox, trace))
            {
                Run(pipeline, 31);
            }

            var lines = File.ReadAllLines(path);
            Assert.Equal("metric,timestamp,value", lines[0]);
            Assert.Equal(32, lines.Length);
            var fields = lines[4].Split(',');
            Assert.Equal(((byte)MetricKind.NetRx).ToString(CultureInfo.InvariantCulture), fields[0]);
            Assert.Equal(Start + 3, long.Parse(fields[1], CultureInfo.InvariantCulture));
            Assert.Equal(3 * 0.1, double.Parse(fields[2], CultureInfo.InvariantCulture));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void CollectorWithTooManySamples_IsRejected()
    {
        var collector = new FakeCollector(_ => []);
        using var outbox = new InMemoryOutbox(1);

        Assert.Throws<ArgumentException>(() => new AgentPipeline(
            HostId, AlgorithmId.Swing, _ => 0.5f, [collector, new WideCollector()], outbox, null, NullLogger.Instance));
    }

    private sealed class WideCollector : IMetricCollector
    {
        public int MaxSamples => 9;

        public int Collect(Span<CollectedSample> destination) => 0;

        public void Dispose()
        {
        }
    }
}
