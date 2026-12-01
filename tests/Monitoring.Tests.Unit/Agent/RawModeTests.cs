using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Agent;
using Monitoring.Agent.Collectors;
using Monitoring.Agent.Outbox;
using Monitoring.Agent.Pipeline;
using Monitoring.Agent.Transport;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Tests.Unit.Agent;

/// <summary>The raw agent mode, baseline level 2 on real data (decision A38).</summary>
public class RawModeTests
{
    private const long Start = 1_760_000_000;
    private static readonly Guid HostId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private sealed class SequenceCollector(Func<long, CollectedSample[]> produce) : IMetricCollector
    {
        private long _call;

        public int MaxSamples => 5;

        public int Collect(Span<CollectedSample> destination)
        {
            var samples = produce(_call++);
            samples.CopyTo(destination);
            return samples.Length;
        }

        public void Dispose()
        {
        }
    }

    private static AgentPipeline Create(IMetricCollector collector, IOutbox outbox) =>
        new(HostId, AlgorithmId.Raw, _ => 0.5f, [collector], outbox, null, NullLogger.Instance);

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

    private static List<(MetricKind Kind, MetricPoint[] Points)> Parse(byte[] body)
    {
        Assert.Equal(EnvelopeError.None, BatchEnvelopeReader.TryCreate(body, out var reader));
        Assert.Equal(AlgorithmId.Raw, reader.Header.Algorithm);
        Assert.Equal(HostId, reader.Header.HostId);
        var series = new List<(MetricKind, MetricPoint[])>();
        while (reader.HasNext)
        {
            Assert.Equal(EnvelopeError.None, reader.TryReadNext(out var section, out var stream));
            Assert.Equal(0f, section.Epsilon);
            Assert.Equal(section.RawCount, section.KnotCount);
            Assert.Equal(section.RawCount * ProtocolConstants.RawPointSize, stream.Length);
            var points = new MetricPoint[section.RawCount];
            for (var i = 0; i < points.Length; i++)
            {
                points[i] = RawPointCodec.Read(stream[(i * ProtocolConstants.RawPointSize)..]);
            }

            series.Add((section.Kind, points));
        }

        Assert.Equal(EnvelopeError.None, reader.Finish());
        return series;
    }

    [Fact]
    public void RawFilterName_IsAValidAgentFilter()
    {
        var options = new AgentOptions { Filter = "raw" };

        Assert.Empty(options.Validate());
        Assert.Equal(AlgorithmId.Raw, options.Algorithm);
    }

    [Fact]
    public void RawPipeline_SealsEverySampleOfTheWindow_As16BytePoints()
    {
        using var outbox = new InMemoryOutbox(100);
        using var pipeline = Create(
            new SequenceCollector(call => [new(MetricKind.CpuUsage, call * 0.5), new(MetricKind.NetRx, 1000 + call)]),
            outbox);

        for (var t = 0; t < 90; t++)
        {
            pipeline.Tick(Start + t);
            if (t > 0 && t % 30 == 0)
            {
                Assert.True(pipeline.Flush(Start + t));
            }
        }

        pipeline.Complete(Start + 89);

        var batches = Drain(outbox).Select(Parse).ToList();
        Assert.Equal(3, batches.Count);
        var cpu = batches.SelectMany(b => b.Where(s => s.Kind == MetricKind.CpuUsage).SelectMany(s => s.Points)).ToArray();
        var net = batches.SelectMany(b => b.Where(s => s.Kind == MetricKind.NetRx).SelectMany(s => s.Points)).ToArray();
        Assert.Equal(Enumerable.Range(0, 90).Select(t => new MetricPoint(Start + t, t * 0.5)), cpu);
        Assert.Equal(Enumerable.Range(0, 90).Select(t => new MetricPoint(Start + t, 1000.0 + t)), net);
        Assert.All(batches, b => Assert.DoesNotContain(b, s => s.Kind == MetricKind.MemUsed));
    }

    [Fact]
    public void RawPipeline_DropsNonFiniteValues_AndSendsAHeartbeatWhenNothingArrives()
    {
        using var outbox = new InMemoryOutbox(100);
        using var pipeline = Create(new SequenceCollector(_ => [new(MetricKind.CpuUsage, double.NaN)]), outbox);

        for (var t = 0; t <= 60; t++)
        {
            pipeline.Tick(Start + t);
            if (t > 0 && t % 30 == 0)
            {
                pipeline.Flush(Start + t);
            }
        }

        var body = Assert.Single(Drain(outbox));
        Assert.Equal(ProtocolConstants.HeaderSize, body.Length);
        Assert.Equal(EnvelopeError.None, BatchHeader.TryRead(body, out var header));
        Assert.Equal(AlgorithmId.Raw, header.Algorithm);
        Assert.Equal(BatchSender.RawPath, BatchSender.PathFor(body));
    }

    [Fact]
    public void OptimizedBodies_GoToTheOptimizedEndpoint()
    {
        Assert.Equal(BatchSender.OptimizedPath, BatchSender.PathFor(BatchAssembler.SealEmpty(AlgorithmId.Swing, HostId, Guid.Empty)));
        Assert.Equal(BatchSender.OptimizedPath, BatchSender.PathFor([1, 2, 3]));
    }
}
