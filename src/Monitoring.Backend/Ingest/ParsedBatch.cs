using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Backend.Ingest;

public sealed record ParsedSeries(
    MetricKind Kind,
    double Epsilon,
    int RawCount,
    int KnotCount,
    int AnchorCount,
    int EncodedBytes,
    MetricPoint[] Points);

public sealed record ParsedBatch(BatchHeader Header, int PayloadBytes, ParsedSeries[] Series);

public readonly record struct ValidationFailure(string Code, string Detail);

public enum IngestOutcome
{
    Created,
    Duplicate,
    UnknownHost,
    Rejected,
}

public readonly record struct IngestResult(IngestOutcome Outcome, ValidationFailure? Failure = null);

/// <summary>Values of <c>telemetry.metric_sample.kind</c>.</summary>
public static class SampleKind
{
    public const short Interpolated = 0;
    public const short Knot = 1;
    public const short Anchor = 2;
}
