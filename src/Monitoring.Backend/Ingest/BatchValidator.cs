using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Backend.Ingest;

public static class BatchValidator
{
    // 9999-12-31T23:59:59Z, the last second DateTimeOffset can represent.
    private const long MaxUnixSeconds = 253_402_300_799;

    /// <summary>Validates a raw-binary batch (algorithm 0) and decodes its points.</summary>
    public static bool TryValidateRaw(ReadOnlySpan<byte> body, out ParsedBatch? batch, out ValidationFailure failure)
    {
        batch = null;
        var error = BatchEnvelopeReader.TryCreate(body, out var reader);
        if (error != EnvelopeError.None)
        {
            failure = FromEnvelope(error);
            return false;
        }

        if (reader.Header.Algorithm != AlgorithmId.Raw)
        {
            failure = new ValidationFailure("unsupported_algorithm", "This endpoint accepts only the raw algorithm.");
            return false;
        }

        var series = new List<ParsedSeries>(reader.Header.SeriesCount);
        var seenKinds = 0;
        while (reader.HasNext)
        {
            error = reader.TryReadNext(out var section, out var stream);
            if (error != EnvelopeError.None)
            {
                failure = FromEnvelope(error);
                return false;
            }

            var kindBit = 1 << (int)section.Kind;
            if ((seenKinds & kindBit) != 0)
            {
                failure = new ValidationFailure("duplicate_series", "A metric kind appears more than once in the batch.");
                return false;
            }

            seenKinds |= kindBit;
            if (!TryDecodeRawSeries(section, stream, out var parsed, out failure))
            {
                return false;
            }

            series.Add(parsed!);
        }

        error = reader.Finish();
        if (error != EnvelopeError.None)
        {
            failure = FromEnvelope(error);
            return false;
        }

        batch = new ParsedBatch(reader.Header, body.Length, [.. series]);
        failure = default;
        return true;
    }

    private static bool TryDecodeRawSeries(
        in SeriesSection section,
        ReadOnlySpan<byte> stream,
        out ParsedSeries? series,
        out ValidationFailure failure)
    {
        series = null;
        if (!RawPointCodec.TryGetCount(stream, out var count)
            || count == 0
            || section.RawCount != count
            || section.KnotCount != count
            || section.AnchorCount != 0
            || section.Epsilon != 0)
        {
            failure = new ValidationFailure(
                "invalid_series",
                "A raw series needs at least one point, epsilon 0, anchor count 0, and raw count and knot count equal to the stream length divided by 16.");
            return false;
        }

        var points = new MetricPoint[count];
        for (var i = 0; i < count; i++)
        {
            var point = RawPointCodec.Read(stream[(i * ProtocolConstants.RawPointSize)..]);
            if (point.Timestamp is < 0 or > MaxUnixSeconds)
            {
                failure = new ValidationFailure("invalid_timestamp", "A timestamp is outside the supported range.");
                return false;
            }

            if (!double.IsFinite(point.Value))
            {
                failure = new ValidationFailure("non_finite_value", "A value is NaN or infinite.");
                return false;
            }

            if (i > 0 && point.Timestamp <= points[i - 1].Timestamp)
            {
                failure = new ValidationFailure("non_monotonic_timestamps", "Timestamps within a series must strictly increase.");
                return false;
            }

            points[i] = point;
        }

        series = new ParsedSeries(section.Kind, section.Epsilon, section.RawCount, section.KnotCount, section.AnchorCount, stream.Length, points);
        failure = default;
        return true;
    }

    private static ValidationFailure FromEnvelope(EnvelopeError error) => error switch
    {
        EnvelopeError.TooShort => new("envelope_too_short", "The body is shorter than the batch header."),
        EnvelopeError.BadMagic => new("bad_magic", "The body does not start with the MS magic bytes."),
        EnvelopeError.UnsupportedVersion => new("unsupported_version", "The protocol version is not supported."),
        EnvelopeError.UnknownAlgorithm => new("unknown_algorithm", "The algorithm ID is not known."),
        EnvelopeError.TruncatedSection => new("truncated_section", "A series section is missing or truncated."),
        EnvelopeError.UnknownMetricKind => new("unknown_metric_kind", "A metric kind ID is not known."),
        EnvelopeError.InvalidEpsilon => new("invalid_epsilon", "Epsilon must be finite and not negative."),
        EnvelopeError.StreamBeyondBody => new("stream_beyond_body", "A stream length exceeds the remaining body."),
        EnvelopeError.InvalidAnchorCount => new("invalid_anchor_count", "The anchor count exceeds the knot count."),
        EnvelopeError.TrailingBytes =>new("trailing_bytes", "Unexpected bytes follow the last series."),
        _ => new("invalid_envelope", "The envelope is malformed."),
    };
}
