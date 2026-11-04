using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Monitoring.Shared.Metrics;

namespace Monitoring.Agent.Collectors.Windows;

/// <summary>
/// <c>cpu.usage</c> from the PDH counter <c>\Processor(_Total)\% Processor Time</c>. When the legacy
/// Processor object is missing (disabled or damaged counter libraries), the same counter of the
/// Processor Information object is used.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsCpuCollector : IMetricCollector
{
    private readonly PdhQuery _query = new();
    private readonly nint _counter;

    public WindowsCpuCollector()
    {
        try
        {
            _counter = _query.AddFirstAvailableCounter(
                @"\Processor(_Total)\% Processor Time",
                @"\Processor Information(_Total)\% Processor Time");
        }
        catch
        {
            _query.Dispose();
            throw;
        }
    }

    public int MaxSamples => 1;

    public int Collect(Span<CollectedSample> destination)
    {
        if (!_query.Collect() || !_query.TryGetDouble(_counter, out var percent))
        {
            return 0;
        }

        destination[0] = new CollectedSample(MetricKind.CpuUsage, Math.Clamp(percent, 0, 100));
        return 1;
    }

    public void Dispose() => _query.Dispose();
}

/// <summary>
/// <c>net.rx</c> and <c>net.tx</c> as the sum over all network interfaces of the PDH rate counters
/// <c>Bytes Received/sec</c> and <c>Bytes Sent/sec</c>. The Network Interface object has no loopback instance.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsNetworkCollector : IMetricCollector
{
    private readonly PdhQuery _query = new();
    private readonly nint _received;
    private readonly nint _sent;

    public WindowsNetworkCollector()
    {
        try
        {
            _received = _query.AddCounter(@"\Network Interface(*)\Bytes Received/sec");
            _sent = _query.AddCounter(@"\Network Interface(*)\Bytes Sent/sec");
        }
        catch
        {
            _query.Dispose();
            throw;
        }
    }

    public int MaxSamples => 2;

    public int Collect(Span<CollectedSample> destination)
    {
        if (!_query.Collect() || !_query.TryGetSum(_received, out var rx) || !_query.TryGetSum(_sent, out var tx))
        {
            return 0;
        }

        destination[0] = new CollectedSample(MetricKind.NetRx, rx);
        destination[1] = new CollectedSample(MetricKind.NetTx, tx);
        return 2;
    }

    public void Dispose() => _query.Dispose();
}

/// <summary><c>mem.used</c> in percent from <c>GlobalMemoryStatusEx</c>: (total - available) / total physical memory.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsMemoryCollector : IMetricCollector
{
    public int MaxSamples => 1;

    public int Collect(Span<CollectedSample> destination)
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status) || !MetricMath.TryUsedPercent(status.TotalPhys, status.AvailPhys, out var percent))
        {
            return 0;
        }

        destination[0] = new CollectedSample(MetricKind.MemUsed, percent);
        return 1;
    }

    public void Dispose()
    {
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
