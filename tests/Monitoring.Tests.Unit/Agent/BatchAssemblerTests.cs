using Monitoring.Agent.Pipeline;
using Monitoring.Shared.Gorilla;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;
using Monitoring.Tests.Unit.Filters;

namespace Monitoring.Tests.Unit.Agent;

public class BatchAssemblerTests
{
    private const long Start = FilterTestSupport.Start;
    private static readonly Guid HostId = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid BatchId = Guid.Parse("0192f0aa-1111-7222-8333-444455556666");

    private static SeriesPipeline Pipeline(MetricKind kind, float epsilon = 0.5f) =>
        new(kind, FilterFactory.Create(AlgorithmId.Swing, epsilon));

    private static void Feed(SeriesPipeline pipeline, int from, int to, double value)
    {
        for (var i = from; i <= to; i++)
        {
            pipeline.Add(new MetricPoint(Start + i, value));
        }
    }

    [Fact]
    public void Seal_WritesOneSectionPerSeriesWithKnots_AndStartsNewStreams()
    {
        using var cpu = Pipeline(MetricKind.CpuUsage, 0.5f);
        using var mem = Pipeline(MetricKind.MemUsed, 0.1f);
        using var disk = Pipeline(MetricKind.DiskUsed);
        Feed(cpu, 0, 9, 20);
        Feed(mem, 0, 4, 40);

        var body = BatchAssembler.Seal(AlgorithmId.Swing, HostId, BatchId, [cpu, mem, disk]);

        Assert.NotNull(body);
        Assert.Equal(EnvelopeError.None, BatchEnvelopeReader.TryCreate(body, out var reader));
        Assert.Equal(new BatchHeader(AlgorithmId.Swing, HostId, BatchId, 2), reader.Header);

        Assert.Equal(EnvelopeError.None, reader.TryReadNext(out var first, out var firstStream));
        Assert.Equal(new SeriesSection(MetricKind.CpuUsage, 0.5f, 10, 2, 0, (ushort)firstStream.Length), first);
        var knots = new MetricPoint[2];
        Assert.True(GorillaDecoder.TryDecode(firstStream, knots));
        Assert.Equal(new MetricPoint(Start, 20), knots[0]);
        Assert.Equal(knots[0], knots[1]);

        Assert.Equal(EnvelopeError.None, reader.TryReadNext(out var second, out var secondStream));
        Assert.Equal(new SeriesSection(MetricKind.MemUsed, 0.1f, 5, 2, 0, (ushort)secondStream.Length), second);
        Assert.Equal(EnvelopeError.None, reader.Finish());

        Assert.False(cpu.HasKnots);
        Assert.False(mem.HasKnots);
        Assert.Null(BatchAssembler.Seal(AlgorithmId.Swing, HostId, Guid.CreateVersion7(), [cpu, mem, disk]));
    }

    [Fact]
    public void Seal_WithoutKnots_ReturnsNull()
    {
        using var cpu = Pipeline(MetricKind.CpuUsage);

        Assert.Null(BatchAssembler.Seal(AlgorithmId.Swing, HostId, BatchId, [cpu]));
        Assert.Null(BatchAssembler.Seal(AlgorithmId.Swing, HostId, BatchId, []));
    }

    [Fact]
    public void RawCount_OfWindowsWithoutKnots_TravelsWithTheNextSection()
    {
        using var cpu = Pipeline(MetricKind.CpuUsage);
        Feed(cpu, 0, 9, 20);
        Assert.NotNull(BatchAssembler.Seal(AlgorithmId.Swing, HostId, Guid.CreateVersion7(), [cpu]));

        // A flat signal emits nothing until the anchor at second 60, so two flush ticks seal no batch.
        Feed(cpu, 10, 29, 20);
        Assert.Null(BatchAssembler.Seal(AlgorithmId.Swing, HostId, Guid.CreateVersion7(), [cpu]));
        Feed(cpu, 30, 49, 20);
        Assert.Null(BatchAssembler.Seal(AlgorithmId.Swing, HostId, Guid.CreateVersion7(), [cpu]));
        Feed(cpu, 50, 60, 20);

        var body = BatchAssembler.Seal(AlgorithmId.Swing, HostId, Guid.CreateVersion7(), [cpu]);

        Assert.NotNull(body);
        Assert.Equal(EnvelopeError.None, BatchEnvelopeReader.TryCreate(body, out var reader));
        Assert.Equal(EnvelopeError.None, reader.TryReadNext(out var section, out var stream));
        Assert.Equal(51, section.RawCount);
        Assert.Equal(1, section.KnotCount);
        Assert.Equal(1, section.AnchorCount);

        // One knot in a new stream is written in full.
        Assert.Equal(16, stream.Length);
        Assert.Equal(ProtocolConstants.HeaderSize + ProtocolConstants.SeriesSectionSize + 16, body.Length);
    }
}
