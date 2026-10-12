using Monitoring.Shared.Metrics;

namespace Monitoring.Agent.Mock;

/// <summary>
/// Deterministic 1 Hz traces for the five metric kinds. The same seed and start always give the same
/// points, and every kind draws from its own random stream.
/// </summary>
public sealed class MockTraceGenerator(int seed)
{
    public static readonly MetricKind[] Kinds =
        [MetricKind.CpuUsage, MetricKind.MemUsed, MetricKind.DiskUsed, MetricKind.NetRx, MetricKind.NetTx];

    private const int MeanSecondsBetweenGaps = 900;

    public MetricPoint[] Generate(MetricKind kind, long startSeconds, int durationSeconds)
    {
        var random = new Random(unchecked(seed * 31 + (int)kind));
        var profile = CreateProfile(kind, random);
        var points = new List<MetricPoint>(durationSeconds);
        var gapUntil = -1;

        for (var t = 0; t < durationSeconds; t++)
        {
            var value = profile(t);
            if (t < gapUntil)
            {
                continue;
            }

            // A gap longer than 2 s makes the pipeline flush and reset (TELEMETRY_PIPELINE.md section 3).
            if (random.Next(MeanSecondsBetweenGaps) == 0)
            {
                gapUntil = t + random.Next(3, 7);
                continue;
            }

            points.Add(new MetricPoint(startSeconds + t, Math.Round(value, 4)));
        }

        return [.. points];
    }

    private static Func<int, double> CreateProfile(MetricKind kind, Random random) => kind switch
    {
        MetricKind.CpuUsage => CpuProfile(random),
        MetricKind.MemUsed => MemoryProfile(random),
        MetricKind.DiskUsed => DiskProfile(random),
        _ => NetworkProfile(random),
    };

    // Plateaus of 1 to 3 minutes with noise and short spikes.
    private static Func<int, double> CpuProfile(Random random)
    {
        double level = 20;
        var nextStep = 0;
        var spikeUntil = -1;
        return t =>
        {
            if (t >= nextStep)
            {
                level = 8 + random.NextDouble() * 50;
                nextStep = t + random.Next(60, 181);
            }

            if (t >= spikeUntil && random.Next(200) == 0)
            {
                spikeUntil = t + random.Next(3, 9);
            }

            var spike = t < spikeUntil ? 30 : 0;
            return Math.Clamp(level + spike + Gaussian(random) * 2, 0, 100);
        };
    }

    // Slow growth, small noise, and an occasional release.
    private static Func<int, double> MemoryProfile(Random random)
    {
        var value = 40.0;
        return t =>
        {
            value += 0.002 + Gaussian(random) * 0.01;
            if (random.Next(600) == 0)
            {
                value -= 3 + random.NextDouble() * 4;
            }

            value = Math.Clamp(value, 5, 95);
            return value + Gaussian(random) * 0.05;
        };
    }

    // Nearly flat with rare small steps, quantized like a real percentage of used space.
    private static Func<int, double> DiskProfile(Random random)
    {
        var value = 62.0;
        return t =>
        {
            if (random.Next(900) == 0)
            {
                value += 0.1 + random.NextDouble() * 0.4;
            }

            return Math.Round(Math.Min(value, 99), 2);
        };
    }

    // Exact zero plateaus, a low idle floor, and bursts.
    private static Func<int, double> NetworkProfile(Random random)
    {
        var mode = 0;
        var modeUntil = 0;
        double burstRate = 0;
        return t =>
        {
            if (t >= modeUntil)
            {
                mode = random.Next(3);
                modeUntil = t + (mode == 2 ? random.Next(5, 31) : random.Next(20, 61));
                burstRate = 1e5 + random.NextDouble() * 5e6;
            }

            return mode switch
            {
                0 => 0,
                1 => Math.Max(0, 2000 + Gaussian(random) * 400),
                _ => Math.Max(0, burstRate * (1 + Gaussian(random) * 0.2)),
            };
        };
    }

    // Irwin-Hall approximation: sum of 12 uniforms minus 6 has mean 0 and variance 1, with no transcendental functions.
    private static double Gaussian(Random random)
    {
        var sum = 0.0;
        for (var i = 0; i < 12; i++)
        {
            sum += random.NextDouble();
        }

        return sum - 6;
    }
}
