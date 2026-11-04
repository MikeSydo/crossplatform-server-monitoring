using Monitoring.Shared.Metrics;

namespace Monitoring.Agent.Collectors;

/// <summary>One sample of the current tick. The tick timestamp is added by the caller.</summary>
public readonly record struct CollectedSample(MetricKind Kind, double Value);

/// <summary>
/// Adapter over one operating-system metric source (stage S0). Only collectors call OS APIs.
/// A delta-based collector writes nothing on its first call and after a counter went backwards.
/// </summary>
public interface IMetricCollector : IDisposable
{
    /// <summary>The most samples one call writes, so the caller can size the destination.</summary>
    int MaxSamples { get; }

    /// <summary>Reads the source once and returns how many samples were written to <paramref name="destination"/>.</summary>
    int Collect(Span<CollectedSample> destination);
}
