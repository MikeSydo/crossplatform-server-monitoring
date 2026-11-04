using Monitoring.Shared.Protocol;

namespace Monitoring.Agent.Pipeline;

/// <summary>Stage S4: seals the current streams of all series into one batch body.</summary>
public static class BatchAssembler
{
    /// <summary>
    /// Writes one section per series that has knots and starts a new stream for each of them. A series
    /// without knots is left out and keeps its raw sample count for a later batch. Returns null when no
    /// series has knots.
    /// </summary>
    public static byte[]? Seal(AlgorithmId algorithm, Guid hostId, Guid batchId, IReadOnlyList<SeriesPipeline> pipelines)
    {
        var count = 0;
        var length = ProtocolConstants.HeaderSize;
        foreach (var t in pipelines)
        {
            if (!t.HasKnots) continue;
            count++;
            length += ProtocolConstants.SeriesSectionSize + t.Stream.Length;
        }

        if (count == 0)
        {
            return null;
        }

        var body = new byte[length];
        var writer = new BatchEnvelopeWriter(body, new BatchHeader(algorithm, hostId, batchId, checked((byte)count)));
        foreach (var pipeline in pipelines)
        {
            if (!pipeline.HasKnots)
            {
                continue;
            }

            if (!writer.TryAddSeries(pipeline.Section, pipeline.Stream))
            {
                throw new InvalidOperationException("The series does not fit the batch body.");
            }

            pipeline.ResetStream();
        }

        return body;
    }

    /// <summary>Idle heartbeat (decision A12): the 37-byte header with series count 0.</summary>
    public static byte[] SealEmpty(AlgorithmId algorithm, Guid hostId, Guid batchId)
    {
        var body = new byte[ProtocolConstants.HeaderSize];
        BatchHeader.Write(body, new BatchHeader(algorithm, hostId, batchId, 0));
        return body;
    }
}
