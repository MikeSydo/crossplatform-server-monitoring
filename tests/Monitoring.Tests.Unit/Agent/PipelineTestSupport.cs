using Monitoring.Agent.Pipeline;
using Monitoring.Shared.Gorilla;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;
using Monitoring.Shared.Reconstruction;

namespace Monitoring.Tests.Unit.Agent;

/// <summary>One sealed stream of a series: its section header and the knots decoded from its bytes.</summary>
internal sealed record SealedStream(SeriesSection Section, MetricPoint[] Knots);

internal static class PipelineTestSupport
{
    /// <summary>
    /// Feeds a trace through a pipeline as the agent does: a seal at every flush window, and only when
    /// the series has knots. The knots come back through the Gorilla decoder, not from the filter.
    /// </summary>
    public static List<SealedStream> Run(
        AlgorithmId algorithm,
        float epsilon,
        MetricPoint[] trace,
        int flush = 30,
        MetricKind kind = MetricKind.CpuUsage,
        bool complete = true)
    {
        using var pipeline = new SeriesPipeline(kind, FilterFactory.Create(algorithm, epsilon));
        var streams = new List<SealedStream>();
        var windowEnd = trace[0].Timestamp + flush;
        foreach (var sample in trace)
        {
            while (sample.Timestamp >= windowEnd)
            {
                Seal(pipeline, streams);
                windowEnd += flush;
            }

            pipeline.Add(sample);
        }

        if (complete)
        {
            pipeline.Complete();
        }

        Seal(pipeline, streams);
        return streams;
    }

    public static void Seal(SeriesPipeline pipeline, List<SealedStream> streams)
    {
        if (!pipeline.HasKnots)
        {
            return;
        }

        var section = pipeline.Section;
        Assert.Equal(pipeline.Stream.Length, section.StreamLength);
        var knots = new MetricPoint[section.KnotCount];
        Assert.True(GorillaDecoder.TryDecode(pipeline.Stream, knots));
        streams.Add(new SealedStream(section, knots));
        pipeline.ResetStream();
    }

    /// <summary>Reconstructs as the backend does: each stream is joined to the last knot of the stream before it.</summary>
    public static List<ReconstructedSample> Reconstruct(AlgorithmId algorithm, List<SealedStream> streams)
    {
        var output = new List<ReconstructedSample>();
        MetricPoint? previous = null;
        foreach (var stream in streams)
        {
            Assert.Equal(ReconstructionError.None, SignalReconstructor.TryExpand(algorithm, previous, stream.Knots, output));
            previous = stream.Knots[^1];
        }

        return output;
    }

    public static MetricPoint[] AllKnots(List<SealedStream> streams) => streams.SelectMany(s => s.Knots).ToArray();

    /// <summary>Splits the knots at run-start markers (a knot written twice) and drops the repeated knot.</summary>
    public static List<List<MetricPoint>> Runs(List<SealedStream> streams)
    {
        var knots = AllKnots(streams);
        var runs = new List<List<MetricPoint>>();
        for (var i = 0; i < knots.Length; i++)
        {
            if (i + 1 < knots.Length && knots[i + 1].Timestamp == knots[i].Timestamp)
            {
                Assert.Equal(knots[i], knots[i + 1]);
                runs.Add([]);
                i++;
            }

            Assert.NotEmpty(runs);
            runs[^1].Add(knots[i]);
        }

        return runs;
    }
}
