using Monitoring.Shared.Filters;
using Monitoring.Shared.Protocol;

namespace Monitoring.Agent.Pipeline;

public static class FilterFactory
{
    /// <summary>Creates the filter of one series. The pass-through filter ignores epsilon.</summary>
    public static ILossyFilter Create(AlgorithmId algorithm, float epsilon) => algorithm switch
    {
        AlgorithmId.Swing => new SwingFilter(epsilon),
        AlgorithmId.Deadband => new DeadbandFilter(epsilon),
        AlgorithmId.Gorilla => new PassThroughFilter(),
        _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "The algorithm has no filter."),
    };
}
