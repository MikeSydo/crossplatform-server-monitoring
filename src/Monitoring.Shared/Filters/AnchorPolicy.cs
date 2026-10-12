namespace Monitoring.Shared.Filters;

/// <summary>
/// Stateless flush decisions of a series pipeline (TELEMETRY_PIPELINE.md sections 3 and 4). Times are
/// Unix seconds.
/// </summary>
public static class AnchorPolicy
{
    /// <summary>T_max: the longest time a run may go without a knot.</summary>
    // ReSharper disable once InconsistentNaming
    public const int TMaxSeconds = 60;

    /// <summary>Samples further apart than this belong to different runs.</summary>
    public const int MaxSampleGapSeconds = 2;

    /// <summary>True when no knot was emitted for T_max, so the filter must be flushed at the current sample.</summary>
    public static bool IsDue(long lastKnotTime, long now) => now - lastKnotTime >= TMaxSeconds;

    /// <summary>True when a knot at <paramref name="now"/> would already be more than T_max after the last one.</summary>
    public static bool IsOverdue(long lastKnotTime, long now) => now - lastKnotTime > TMaxSeconds;

    public static bool IsGap(long previousSampleTime, long sampleTime) =>
        sampleTime - previousSampleTime > MaxSampleGapSeconds;
}
