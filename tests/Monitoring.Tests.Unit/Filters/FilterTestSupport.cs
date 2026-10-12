using Monitoring.Shared.Filters;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;
using Monitoring.Shared.Reconstruction;

namespace Monitoring.Tests.Unit.Filters;

internal static class FilterTestSupport
{
    public const long Start = 1_760_000_000;

    public static readonly string[] TraceNames =
    [
        "constant", "step", "growth", "decrease", "alternating", "sawtooth", "noise", "random walk",
        "large noisy", "uneven spacing",
    ];

    /// <summary>Deterministic synthetic traces. Noisy ones use fixed seeds.</summary>
    public static MetricPoint[] Trace(string name, int count = 400) => name switch
    {
        "constant" => Build(count, _ => 42.5),
        "step" => Build(count, i => i < count / 2 ? 10 : 35),
        "growth" => Build(count, i => 5 + i * 0.125),
        "decrease" => Build(count, i => 90 - i * 0.3),
        "alternating" => Build(count, i => i % 2 == 0 ? 20 : 23),
        "sawtooth" => Build(count, i => i % 25 * 1.5),
        "noise" => Noise(count, seed: 101, center: 50, amplitude: 4),
        "random walk" => RandomWalk(count, seed: 102),
        "large noisy" => Noise(count, seed: 103, center: 2_500_000, amplitude: 400_000),
        "uneven spacing" => UnevenSpacing(count, seed: 104),
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };

    public static MetricPoint[] Build(int count, Func<int, double> value) =>
        Enumerable.Range(0, count).Select(i => new MetricPoint(Start + i, value(i))).ToArray();

    private static MetricPoint[] Noise(int count, int seed, double center, double amplitude)
    {
        var random = new Random(seed);
        return Build(count, _ => center + (random.NextDouble() * 2 - 1) * amplitude);
    }

    private static MetricPoint[] RandomWalk(int count, int seed)
    {
        var random = new Random(seed);
        var value = 30.0;
        return Build(count, _ => value += random.NextDouble() - 0.5);
    }

    // Samples 1 or 2 s apart: a missed tick is not a gap.
    private static MetricPoint[] UnevenSpacing(int count, int seed)
    {
        var random = new Random(seed);
        var points = new MetricPoint[count];
        var timestamp = Start;
        for (var i = 0; i < count; i++)
        {
            points[i] = new MetricPoint(timestamp, 60 + Math.Sin(i / 9.0) * 15 + random.NextDouble());
            timestamp += random.Next(4) == 0 ? 2 : 1;
        }

        return points;
    }

    /// <summary>Runs the bare filter over a trace and closes it at the end. No anchors, no gaps.</summary>
    public static List<MetricPoint> Run(ILossyFilter filter, ReadOnlySpan<MetricPoint> trace)
    {
        var knots = new List<MetricPoint>();
        foreach (var sample in trace)
        {
            if (filter.TryAdd(sample, out var knot))
            {
                knots.Add(knot);
            }
        }

        if (filter.TryFlush(out var last))
        {
            knots.Add(last);
        }

        return knots;
    }

    /// <summary>
    /// Y_max of one run: every original sample against the shared reconstruction between the two knots
    /// around it. Fails when a sample is not covered by the knots.
    /// </summary>
    public static double MaxError(AlgorithmId algorithm, ReadOnlySpan<MetricPoint> trace, List<MetricPoint> knots)
    {
        var max = 0.0;
        var next = 0;
        foreach (var sample in trace)
        {
            while (next < knots.Count && knots[next].Timestamp < sample.Timestamp)
            {
                next++;
            }

            Assert.True(next < knots.Count, $"No knot at or after {sample.Timestamp}.");
            double reconstructed;
            if (knots[next].Timestamp == sample.Timestamp)
            {
                reconstructed = knots[next].Value;
            }
            else
            {
                Assert.True(next > 0, $"No knot at or before {sample.Timestamp}.");
                reconstructed = SignalReconstructor.ValueAt(algorithm, knots[next - 1], knots[next], sample.Timestamp);
            }

            max = Math.Max(max, Math.Abs(sample.Value - reconstructed));
        }

        return max;
    }

    /// <summary>
    /// Allowed excess over epsilon. Deadband and pass-through are exact. Swing computes slopes, knot
    /// values, and interpolated values in float64, so its bound holds up to rounding: 1e-12 relative to
    /// the largest magnitude of the trace (at least 1), thousands of times the rounding unit and far
    /// below any epsilon in use.
    /// </summary>
    public static double Tolerance(AlgorithmId algorithm, ReadOnlySpan<MetricPoint> trace)
    {
        if (algorithm != AlgorithmId.Swing)
        {
            return 0;
        }

        var scale = 1.0;
        foreach (var sample in trace)
        {
            scale = Math.Max(scale, Math.Abs(sample.Value));
        }

        return 1e-12 * scale;
    }

    public static ILossyFilter Create(AlgorithmId algorithm, float epsilon) => algorithm switch
    {
        AlgorithmId.Swing => new SwingFilter(epsilon),
        AlgorithmId.Deadband => new DeadbandFilter(epsilon),
        AlgorithmId.Gorilla => new PassThroughFilter(),
        _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, null),
    };
}
