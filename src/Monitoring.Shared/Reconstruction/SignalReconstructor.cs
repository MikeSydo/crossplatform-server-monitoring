using Monitoring.Shared.Filters;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Shared.Reconstruction;

/// <summary>One point of the reconstructed 1 Hz signal: a transmitted knot or a value derived between two knots.</summary>
public readonly record struct ReconstructedSample(long Timestamp, double Value, bool IsKnot);

public enum ReconstructionError
{
    None = 0,
    UnsupportedAlgorithm,
    NonMonotonicTimestamps,
    InvalidRunMarker,
}

/// <summary>
/// The only reconstruction of a filtered signal. The backend and the error-bound tests both call it.
/// The method follows the algorithm ID: linear interpolation for Swing and pass-through, step-hold
/// for Deadband.
/// </summary>
public static class SignalReconstructor
{
    /// <summary>Reconstructed value at a time between two joined knots.</summary>
    public static double ValueAt(AlgorithmId algorithm, in MetricPoint previous, in MetricPoint next, long timestamp) =>
        algorithm == AlgorithmId.Deadband
            ? previous.Value
            : previous.Value + (next.Value - previous.Value)
                * (timestamp - previous.Timestamp) / (next.Timestamp - previous.Timestamp);

    /// <summary>
    /// Appends the knots of one stream and the whole seconds between joined knots to <paramref name="output"/>.
    /// <paramref name="previous"/> is the last knot of the earlier stream of the series, if any.
    /// Two knots are not joined when the second starts a run (it is written twice in a row, same time
    /// and value) or when they are more than T_max apart, so a gap is never bridged and a knot adds at
    /// most T_max - 1 points.
    /// </summary>
    public static ReconstructionError TryExpand(
        AlgorithmId algorithm,
        MetricPoint? previous,
        ReadOnlySpan<MetricPoint> knots,
        List<ReconstructedSample> output)
    {
        if (algorithm is not (AlgorithmId.Swing or AlgorithmId.Deadband or AlgorithmId.Gorilla))
        {
            return ReconstructionError.UnsupportedAlgorithm;
        }

        var hasPrevious = previous.HasValue;
        var last = previous.GetValueOrDefault();
        for (var i = 0; i < knots.Length; i++)
        {
            var knot = knots[i];
            var startsRun = i + 1 < knots.Length && knots[i + 1].Timestamp == knot.Timestamp;
            if (startsRun
                && BitConverter.DoubleToUInt64Bits(knots[i + 1].Value) != BitConverter.DoubleToUInt64Bits(knot.Value))
            {
                return ReconstructionError.InvalidRunMarker;
            }

            if (hasPrevious)
            {
                if (knot.Timestamp <= last.Timestamp)
                {
                    return ReconstructionError.NonMonotonicTimestamps;
                }

                // Unsigned, so the distance between any two ordered timestamps is exact.
                var distance = (ulong)(knot.Timestamp - last.Timestamp);
                if (!startsRun && distance <= AnchorPolicy.TMaxSeconds)
                {
                    for (var t = last.Timestamp + 1; t < knot.Timestamp; t++)
                    {
                        output.Add(new ReconstructedSample(t, ValueAt(algorithm, last, knot, t), IsKnot: false));
                    }
                }
            }

            output.Add(new ReconstructedSample(knot.Timestamp, knot.Value, IsKnot: true));
            last = knot;
            hasPrevious = true;
            if (startsRun)
            {
                i++;
            }
        }

        return ReconstructionError.None;
    }
}
