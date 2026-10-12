namespace Monitoring.Shared.Metrics;

/// <summary>One sample or knot: Unix seconds and the metric value. Exactly 16 bytes.</summary>
public readonly record struct MetricPoint(long Timestamp, double Value);
