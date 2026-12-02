using Monitoring.Shared.Metrics;

namespace Monitoring.Agent.Mock;

/// <summary>Load profile of a mock trace (decision A40).</summary>
public enum MockProfile
{
    /// <summary>The original trace: plateaus, spikes, drift, and bursts. Unchanged, so earlier results stay reproducible.</summary>
    Mixed,

    /// <summary>A host at rest: low CPU, flat memory and disk, background network traffic.</summary>
    Idle,

    /// <summary>A host under load: long CPU bursts, memory growth and release, disk writes, sustained network transfer.</summary>
    Load,
}

/// <summary>
/// Deterministic 1 Hz traces for the five metric kinds. The same seed, profile, and start always give the
/// same points, and every kind draws from its own random stream.
/// </summary>
public sealed class MockTraceGenerator(int seed, MockProfile profile = MockProfile.Mixed)
{
    public static readonly MetricKind[] Kinds =
        [MetricKind.CpuUsage, MetricKind.MemUsed, MetricKind.DiskUsed, MetricKind.NetRx, MetricKind.NetTx];

    private const int MeanSecondsBetweenGaps = 900;

    public MetricPoint[] Generate(MetricKind kind, long startSeconds, int durationSeconds)
    {
        var random = new Random(unchecked(seed * 31 + (int)kind));
        var valueAt = CreateProfile(kind, random);
        var points = new List<MetricPoint>(durationSeconds);
        var gapUntil = -1;

        for (var t = 0; t < durationSeconds; t++)
        {
            var value = valueAt(t);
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

    public static bool TryParseProfile(string? name, out MockProfile profile)
    {
        (var known, profile) = name?.ToLowerInvariant() switch
        {
            "mixed" => (true, MockProfile.Mixed),
            "idle" => (true, MockProfile.Idle),
            "load" => (true, MockProfile.Load),
            _ => (false, MockProfile.Mixed),
        };
        return known;
    }

    private Func<int, double> CreateProfile(MetricKind kind, Random random) => (profile, kind) switch
    {
        (MockProfile.Idle, MetricKind.CpuUsage) => IdleCpuProfile(random),
        (MockProfile.Idle, MetricKind.MemUsed) => IdleMemoryProfile(random),
        (MockProfile.Idle, MetricKind.DiskUsed) => IdleDiskProfile(random),
        (MockProfile.Idle, _) => IdleNetworkProfile(random),
        (MockProfile.Load, MetricKind.CpuUsage) => LoadCpuProfile(random),
        (MockProfile.Load, MetricKind.MemUsed) => LoadMemoryProfile(random),
        (MockProfile.Load, MetricKind.DiskUsed) => LoadDiskProfile(random),
        (MockProfile.Load, _) => LoadNetworkProfile(random),
        (_, MetricKind.CpuUsage) => CpuProfile(random),
        (_, MetricKind.MemUsed) => MemoryProfile(random),
        (_, MetricKind.DiskUsed) => DiskProfile(random),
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

    // Idle: a low level that changes every 5 to 20 minutes, small noise, and rare short background tasks.
    private static Func<int, double> IdleCpuProfile(Random random)
    {
        double level = 2;
        var nextStep = 0;
        var taskUntil = -1;
        double taskLevel = 0;
        return t =>
        {
            if (t >= nextStep)
            {
                level = 1 + random.NextDouble() * 3;
                nextStep = t + random.Next(300, 1201);
            }

            if (t >= taskUntil && random.Next(1800) == 0)
            {
                taskUntil = t + random.Next(2, 6);
                taskLevel = 4 + random.NextDouble() * 6;
            }

            var task = t < taskUntil ? taskLevel : 0;
            return Math.Clamp(level + task + Gaussian(random) * 0.4, 0, 100);
        };
    }

    // Idle: almost flat with tiny noise and a rare small change, as caches settle.
    private static Func<int, double> IdleMemoryProfile(Random random)
    {
        var value = 30.0;
        return t =>
        {
            value += Gaussian(random) * 0.002;
            if (random.Next(3600) == 0)
            {
                value += (random.NextDouble() - 0.5) * 1.0;
            }

            value = Math.Clamp(value, 5, 95);
            return value + Gaussian(random) * 0.01;
        };
    }

    // Idle: flat, with a rare 0.01 step from log growth.
    private static Func<int, double> IdleDiskProfile(Random random)
    {
        var value = 45.0;
        return t =>
        {
            if (random.Next(7200) == 0)
            {
                value += 0.01;
            }

            return Math.Round(Math.Min(value, 99), 2);
        };
    }

    // Idle: a background floor of a few hundred bytes per second and short keep-alive or update bursts.
    private static Func<int, double> IdleNetworkProfile(Random random)
    {
        var burstUntil = -1;
        double burstRate = 0;
        return t =>
        {
            if (t >= burstUntil && random.Next(300) == 0)
            {
                burstUntil = t + random.Next(1, 4);
                burstRate = 2e4 + random.NextDouble() * 3e4;
            }

            return t < burstUntil
                ? Math.Max(0, burstRate * (1 + Gaussian(random) * 0.2))
                : Math.Max(0, 500 + Gaussian(random) * 150);
        };
    }

    // Load: busy periods of 2 to 15 minutes at 40 to 100 percent, separated by quieter periods of 0.5 to 2 minutes.
    private static Func<int, double> LoadCpuProfile(Random random)
    {
        double level = 60;
        var nextStep = 0;
        return t =>
        {
            if (t >= nextStep)
            {
                var busy = random.Next(4) != 0;
                level = busy ? 40 + random.NextDouble() * 60 : 15 + random.NextDouble() * 20;
                nextStep = t + (busy ? random.Next(120, 901) : random.Next(30, 121));
            }

            return Math.Clamp(level + Gaussian(random) * 5, 0, 100);
        };
    }

    // Load: growth of 0.01 to 0.05 percent per second up to 70 to 90 percent, then a release to 35 to 50 percent.
    private static Func<int, double> LoadMemoryProfile(Random random)
    {
        var value = 40.0;
        var rate = 0.03;
        var ceiling = 80.0;
        return t =>
        {
            value += rate + Gaussian(random) * 0.02;
            if (value >= ceiling)
            {
                value = 35 + random.NextDouble() * 15;
                rate = 0.01 + random.NextDouble() * 0.04;
                ceiling = 70 + random.NextDouble() * 20;
            }

            value = Math.Clamp(value, 5, 95);
            return value + Gaussian(random) * 0.1;
        };
    }

    // Load: write periods grow the used space and cleanups free 2 to 5 percent, quantized like a real percentage.
    private static Func<int, double> LoadDiskProfile(Random random)
    {
        var value = 55.0;
        var writing = false;
        var periodUntil = 0;
        double rate = 0;
        return t =>
        {
            if (t >= periodUntil)
            {
                writing = random.Next(2) == 0;
                periodUntil = t + random.Next(300, 1801);
                rate = 0.001 + random.NextDouble() * 0.002;
            }

            if (writing)
            {
                value += rate;
            }

            if (value > 85 || random.Next(14400) == 0)
            {
                value = Math.Max(50, value - (2 + random.NextDouble() * 3));
            }

            return Math.Round(Math.Min(value, 99), 2);
        };
    }

    // Load: transfers of 1 to 50 MB/s for 1 to 10 minutes with 15 % variation, and short low-rate pauses.
    private static Func<int, double> LoadNetworkProfile(Random random)
    {
        double rate = 1e6;
        var modeUntil = 0;
        return t =>
        {
            if (t >= modeUntil)
            {
                var transfer = random.Next(5) != 0;
                rate = transfer ? 1e6 + random.NextDouble() * 4.9e7 : 1e4 + random.NextDouble() * 9e4;
                modeUntil = t + (transfer ? random.Next(60, 601) : random.Next(10, 61));
            }

            return Math.Max(0, rate * (1 + Gaussian(random) * 0.15));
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
