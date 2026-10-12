using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Shared.Filters;

/// <summary>
/// Error-bounded filter of one series. For every sample added, the reconstruction selected by
/// <see cref="Algorithm"/> stays within <see cref="Epsilon"/> of it. Samples must arrive in strictly
/// increasing time order.
/// </summary>
public interface ILossyFilter
{
    AlgorithmId Algorithm { get; }

    /// <summary>Maximum absolute error, in the unit of the metric. Single precision, because that is what the envelope carries.</summary>
    float Epsilon { get; }

    /// <summary>Consumes a sample. Returns true when it produced a final knot.</summary>
    bool TryAdd(in MetricPoint sample, out MetricPoint knot);

    /// <summary>
    /// Closes what is open at the latest sample without breaking the error bound. Returns false when
    /// the latest sample is already a knot. The filter continues from the flushed knot.
    /// </summary>
    bool TryFlush(out MetricPoint knot);

    /// <summary>Forgets everything. The next sample starts a new run.</summary>
    void Reset();
}
