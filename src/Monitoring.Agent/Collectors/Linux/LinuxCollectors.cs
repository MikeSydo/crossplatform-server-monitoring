using System.Diagnostics;
using System.Runtime.Versioning;
using Monitoring.Shared.Metrics;

namespace Monitoring.Agent.Collectors.Linux;

/// <summary><c>cpu.usage</c> from deltas of the aggregate cpu line of /proc/stat.</summary>
[SupportedOSPlatform("linux")]
public sealed class LinuxCpuCollector : IMetricCollector
{
    private readonly ProcFile _stat = new("/proc/stat", 4096);
    private CpuTimes _previous;
    private bool _hasPrevious;

    public int MaxSamples => 1;

    public int Collect(Span<CollectedSample> destination)
    {
        if (!ProcParsers.TryParseCpu(_stat.ReadStart(), out var current))
        {
            return 0;
        }

        var hadPrevious = _hasPrevious;
        var ok = MetricMath.TryCpuUsage(_previous, current, out var percent);
        _previous = current;
        _hasPrevious = true;
        if (!hadPrevious || !ok)
        {
            return 0;
        }

        destination[0] = new CollectedSample(MetricKind.CpuUsage, percent);
        return 1;
    }

    public void Dispose() => _stat.Dispose();
}

/// <summary><c>mem.used</c> in percent: (MemTotal - MemAvailable) / MemTotal from /proc/meminfo.</summary>
[SupportedOSPlatform("linux")]
public sealed class LinuxMemoryCollector : IMetricCollector
{
    private readonly ProcFile _meminfo = new("/proc/meminfo", 4096);

    public int MaxSamples => 1;

    public int Collect(Span<CollectedSample> destination)
    {
        if (!ProcParsers.TryParseMemory(_meminfo.ReadAll(), out var total, out var available)
            || !MetricMath.TryUsedPercent(total, available, out var percent))
        {
            return 0;
        }

        destination[0] = new CollectedSample(MetricKind.MemUsed, percent);
        return 1;
    }

    public void Dispose() => _meminfo.Dispose();
}

/// <summary>
/// <c>net.rx</c> and <c>net.tx</c> in bytes per second from /proc/net/dev byte counters (without
/// <c>lo</c>), divided by the measured elapsed time.
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class LinuxNetworkCollector : IMetricCollector
{
    private readonly ProcFile _netDev = new("/proc/net/dev", 16 * 1024);
    private ulong _previousRx;
    private ulong _previousTx;
    private long _previousTicks;
    private bool _hasPrevious;

    public int MaxSamples => 2;

    public int Collect(Span<CollectedSample> destination)
    {
        var ticks = Stopwatch.GetTimestamp();
        if (!ProcParsers.TryParseNetwork(_netDev.ReadAll(), out var rx, out var tx))
        {
            return 0;
        }

        var elapsed = Stopwatch.GetElapsedTime(_previousTicks, ticks).TotalSeconds;
        var hadPrevious = _hasPrevious;
        var rxOk = MetricMath.TryRate(_previousRx, rx, elapsed, out var rxRate);
        var txOk = MetricMath.TryRate(_previousTx, tx, elapsed, out var txRate);
        (_previousRx, _previousTx, _previousTicks, _hasPrevious) = (rx, tx, ticks, true);
        if (!hadPrevious || !rxOk || !txOk)
        {
            return 0;
        }

        destination[0] = new CollectedSample(MetricKind.NetRx, rxRate);
        destination[1] = new CollectedSample(MetricKind.NetTx, txRate);
        return 2;
    }

    public void Dispose() => _netDev.Dispose();
}
