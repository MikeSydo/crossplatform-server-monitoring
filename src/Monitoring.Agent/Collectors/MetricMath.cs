namespace Monitoring.Agent.Collectors;

/// <summary>Cumulative CPU times: idle (including I/O wait) and the total of all states, in any common unit.</summary>
public readonly record struct CpuTimes(ulong Idle, ulong Total);

/// <summary>Pure conversions from OS counters to metric values, shared by the Linux and Windows collectors.</summary>
public static class MetricMath
{
    /// <summary>
    /// Busy share between two readings in percent. False when no time passed or a counter went
    /// backwards (reset or wraparound), so that tick yields no sample.
    /// </summary>
    public static bool TryCpuUsage(in CpuTimes previous, in CpuTimes current, out double percent)
    {
        percent = 0;
        if (current.Total <= previous.Total || current.Idle < previous.Idle)
        {
            return false;
        }

        var total = current.Total - previous.Total;
        var idle = current.Idle - previous.Idle;
        if (idle > total)
        {
            return false;
        }

        percent = (1.0 - (double)idle / total) * 100.0;
        return true;
    }

    /// <summary>Used memory in percent: (total - available) / total.</summary>
    public static bool TryUsedPercent(ulong total, ulong available, out double percent)
    {
        percent = 0;
        if (total == 0 || available > total)
        {
            return false;
        }

        percent = (double)(total - available) / total * 100.0;
        return true;
    }

    /// <summary>
    /// Bytes per second from two byte counters. False when no time passed or the counter went
    /// backwards (interface reset or 32-bit wraparound), so that tick yields no sample.
    /// </summary>
    public static bool TryRate(ulong previous, ulong current, double elapsedSeconds, out double rate)
    {
        rate = 0;
        if (elapsedSeconds <= 0 || current < previous)
        {
            return false;
        }

        rate = (current - previous) / elapsedSeconds;
        return true;
    }
}
