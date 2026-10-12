using Monitoring.Shared.Gorilla;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Backend.Ingest;

public static class BatchValidator
{
    // 9999-12-31T23:59:59Z, the last second DateTimeOffset can represent.
    private const long MaxUnixSeconds = 253_402_300_799;

    // A Gorilla stream starts with a full knot: 64-bit timestamp and 64-bit value.
    private const int MinStreamBytes = 16;

    /// <summary>Validates a raw-binary batch (algorithm 0) and decodes its points.</summary>
    public static bool TryValidateRaw(ReadOnlySpan<byte> body, out ParsedBatch? batch, out ValidationFailure failure) =>
        TryValidate(body, raw: true, out batch, out failure);

    /// <summary>Validates a Gorilla-coded batch (Swing, Deadband, or pass-through) and decodes its knots.</summary>
    public static bool TryValidateOptimized(ReadOnlySpan<byte> body, out ParsedBatch? batch, out ValidationFailure failure) =>
        TryValidate(body, raw: false, out batch, out failure);

    private static bool TryValidate(ReadOnlySpan<byte> body, bool raw, out ParsedBatch? batch, out ValidationFailure failure)
    {
        batch = null;
        var error = BatchEnvelopeReader.TryCreate(body, out var reader);
        if (error != EnvelopeError.None)
        {
            failure = FromEnvelope(error);
            return false;
        }

        if (raw != (reader.Header.Algorithm == AlgorithmId.Raw))
        {
            failure = new ValidationFailure(
                "unsupported_algorithm",
                raw ? "This endpoint accepts only the raw algorithm." : "This endpoint does not accept the raw algorithm.");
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
            if (raw
                    ? !TryDecodeRawSeries(section, stream, out var parsed, out failure)
                    : !TryDecodeGorillaSeries(reader.Header.Algorithm, section, stream, out parsed, out failure))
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
            if (!TryCheckPoint(point, out failure))
            {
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

    // Knot order and run-start markers are checked by the reconstruction, which also knows the stored last knot.
    private static bool TryDecodeGorillaSeries(
        AlgorithmId algorithm,
        in SeriesSection section,
        ReadOnlySpan<byte> stream,
        out ParsedSeries? series,
        out ValidationFailure failure)
    {
        series = null;
        if (section.KnotCount == 0 || (algorithm == AlgorithmId.Gorilla && section.Epsilon != 0))
        {
            failure = new ValidationFailure(
                "invalid_series",
                "A series needs at least one knot, and epsilon 0 when no lossy filter is used.");
            return false;
        }

        // The first knot takes 16 bytes and every later one at least 2 bits, which bounds the allocation by the stream length.
        var knots = stream.Length >= MinStreamBytes && section.KnotCount - 1 <= (stream.Length - MinStreamBytes) * 4
            ? new MetricPoint[section.KnotCount]
            : null;
        if (knots is null || !GorillaDecoder.TryDecode(stream, knots))
        {
            failure = new ValidationFailure("invalid_stream", "A Gorilla stream is truncated or malformed for its knot count.");
            return false;
        }

        foreach (var knot in knots)
        {
            if (!TryCheckPoint(knot, out failure))
            {
                return false;
            }
        }

        series = new ParsedSeries(section.Kind, section.Epsilon, section.RawCount, section.KnotCount, section.AnchorCount, stream.Length, knots);
        failure = default;
        return true;
    }

    private static bool TryCheckPoint(in MetricPoint point, out ValidationFailure failure)
    {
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

        failure = default;
        return true;
    }

    private static ValidationFailure FromEnvelope(EnvelopeError error) => error switch
    {
        EnvelopeError.TooShort => new ValidationFailure("envelope_too_short", "The body is shorter than the batch header."),
        EnvelopeError.BadMagic => new ValidationFailure("bad_magic", "The body does not start with the MS magic bytes."),
        EnvelopeError.UnsupportedVersion => new ValidationFailure("unsupported_version", "The protocol version is not supported."),
        EnvelopeError.UnknownAlgorithm => new ValidationFailure("unknown_algorithm", "The algorithm ID is not known."),
        EnvelopeError.TruncatedSection => new ValidationFailure("truncated_section", "A series section is missing or truncated."),
        EnvelopeError.UnknownMetricKind => new ValidationFailure("unknown_metric_kind", "A metric kind ID is not known."),
        EnvelopeError.InvalidEpsilon => new ValidationFailure("invalid_epsilon", "Epsilon must be finite and not negative."),
        EnvelopeError.StreamBeyondBody => new ValidationFailure("stream_beyond_body", "A stream length exceeds the remaining body."),
        EnvelopeError.InvalidAnchorCount => new ValidationFailure("invalid_anchor_count", "The anchor count exceeds the knot count."),
        EnvelopeError.TrailingBytes =>new ValidationFailure("trailing_bytes", "Unexpected bytes follow the last series."),
        _ => new ValidationFailure("invalid_envelope", "The envelope is malformed."),
    };
}
