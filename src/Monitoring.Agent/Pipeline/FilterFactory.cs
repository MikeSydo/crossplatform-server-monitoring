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

    /// <summary>
    /// Parses the configured filter name: swing, deadband, gorilla (pass-through), or raw (no filter and no
    /// encoder, baseline level 2, decision A38). Raw has no <see cref="Create"/> filter.
    /// </summary>
    public static bool TryParse(string? name, out AlgorithmId algorithm)
    {
        (var known, algorithm) = name?.ToLowerInvariant() switch
        {
            "swing" => (true, AlgorithmId.Swing),
            "deadband" => (true, AlgorithmId.Deadband),
            "gorilla" => (true, AlgorithmId.Gorilla),
            "raw" => (true, AlgorithmId.Raw),
            _ => (false, AlgorithmId.Raw),
        };
        return known;
    }
}
