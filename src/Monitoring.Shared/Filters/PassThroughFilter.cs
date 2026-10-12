using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Shared.Filters;

/// <summary>No lossy stage: every sample is a knot. Baseline level 3 (Gorilla only, Y = 0).</summary>
public sealed class PassThroughFilter : ILossyFilter
{
    public AlgorithmId Algorithm => AlgorithmId.Gorilla;

    public float Epsilon => 0f;

    public bool TryAdd(in MetricPoint sample, out MetricPoint knot)
    {
        knot = sample;
        return true;
    }

    public bool TryFlush(out MetricPoint knot)
    {
        knot = default;
        return false;
    }

    public void Reset()
    {
    }
}
