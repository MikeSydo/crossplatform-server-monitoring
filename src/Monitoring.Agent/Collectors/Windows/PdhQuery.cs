using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Monitoring.Agent.Collectors.Windows;

/// <summary>Status checks for PDH formatted values, kept free of Windows calls so they can be tested anywhere.</summary>
public static class PdhStatus
{
    public const uint Success = 0;
    public const uint MoreData = 0x800007D2;

    /// <summary>PDH_CSTATUS_VALID_DATA or PDH_CSTATUS_NEW_DATA. The first collection of a rate counter has neither.</summary>
    public static bool IsValidData(uint counterStatus) => counterStatus is 0 or 1;
}

/// <summary>
/// A PDH query with English counter paths, so the counters resolve on localized Windows too. Rate
/// counters need two collections, so the first <see cref="Collect"/> yields no valid value.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class PdhQuery : IDisposable
{
    private const uint FormatDouble = 0x00000200;

    // PDH_FMT_COUNTERVALUE_ITEM_W: name pointer, then the 16-byte value 8-byte aligned (status, padding, double).
    private const int ItemSize = 24;
    private const int ItemStatusOffset = 8;
    private const int ItemValueOffset = 16;

    private readonly nint _query;
    private nint _arrayBuffer;
    private uint _arrayBufferSize;

    public PdhQuery()
    {
        Check(PdhOpenQueryW(null, 0, out _query), "PdhOpenQuery");
    }

    public nint AddCounter(string englishPath)
    {
        Check(PdhAddEnglishCounterW(_query, englishPath, 0, out var counter), $"PdhAddEnglishCounter({englishPath})");
        return counter;
    }

    /// <summary>Adds the first of the paths whose counter object exists on this machine.</summary>
    public nint AddFirstAvailableCounter(params string[] englishPaths)
    {
        foreach (var path in englishPaths)
        {
            if (PdhAddEnglishCounterW(_query, path, 0, out var counter) == PdhStatus.Success)
            {
                return counter;
            }
        }

        throw new InvalidOperationException($"None of the PDH counters is available: {string.Join(", ", englishPaths)}.");
    }

    public bool Collect() => PdhCollectQueryData(_query) == PdhStatus.Success;

    public bool TryGetDouble(nint counter, out double value)
    {
        value = 0;
        if (PdhGetFormattedCounterValue(counter, FormatDouble, out _, out var formatted) != PdhStatus.Success
            || !PdhStatus.IsValidData(formatted.CStatus))
        {
            return false;
        }

        value = formatted.DoubleValue;
        return true;
    }

    /// <summary>Sums every instance of a wildcard counter. False if any instance has no valid data yet.</summary>
    public bool TryGetSum(nint counter, out double sum)
    {
        sum = 0;
        var size = _arrayBufferSize;
        var status = PdhGetFormattedCounterArrayW(counter, FormatDouble, ref size, out var count, _arrayBuffer);
        if (status == PdhStatus.MoreData)
        {
            // The buffer is kept and only grows, so steady-state ticks do not allocate.
            Marshal.FreeHGlobal(_arrayBuffer);
            _arrayBuffer = Marshal.AllocHGlobal((nint)size);
            _arrayBufferSize = size;
            status = PdhGetFormattedCounterArrayW(counter, FormatDouble, ref size, out count, _arrayBuffer);
        }

        if (status != PdhStatus.Success)
        {
            return false;
        }

        for (var i = 0; i < count; i++)
        {
            var item = _arrayBuffer + i * ItemSize;
            if (!PdhStatus.IsValidData((uint)Marshal.ReadInt32(item, ItemStatusOffset)))
            {
                return false;
            }

            sum += BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, ItemValueOffset));
        }

        return true;
    }

    public void Dispose()
    {
        PdhCloseQuery(_query);
        Marshal.FreeHGlobal(_arrayBuffer);
        _arrayBuffer = 0;
    }

    private static void Check(uint status, string function)
    {
        if (status != PdhStatus.Success)
        {
            throw new InvalidOperationException($"{function} failed with status 0x{status:X8}.");
        }
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct FormattedValue
    {
        [FieldOffset(0)] public uint CStatus;
        [FieldOffset(8)] public double DoubleValue;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PdhOpenQueryW(string? dataSource, nint userData, out nint query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PdhAddEnglishCounterW(nint query, string fullCounterPath, nint userData, out nint counter);

    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhGetFormattedCounterValue(nint counter, uint format, out uint type, out FormattedValue value);

    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint bufferSize, out uint itemCount, nint itemBuffer);

    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhCloseQuery(nint query);
}
