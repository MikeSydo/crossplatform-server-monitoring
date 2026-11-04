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

    /// <summary>Parses the configured filter name: swing, deadband, or gorilla (pass-through).</summary>
    public static bool TryParse(string? name, out AlgorithmId algorithm)
    {
        (var known, algorithm) = name?.ToLowerInvariant() switch
        {
            "swing" => (true, AlgorithmId.Swing),
            "deadband" => (true, AlgorithmId.Deadband),
            "gorilla" => (true, AlgorithmId.Gorilla),
            _ => (false, AlgorithmId.Raw),
        };
        return known;
    }
}
