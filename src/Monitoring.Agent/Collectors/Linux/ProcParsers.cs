using System.Buffers.Text;

namespace Monitoring.Agent.Collectors.Linux;

/// <summary>
/// Allocation-free parsers for the /proc files the Linux collectors read. They work on the raw ASCII
/// bytes and return false for content they do not understand.
/// </summary>
public static class ProcParsers
{
    /// <summary>
    /// Aggregate <c>cpu</c> line of /proc/stat: user nice system idle iowait irq softirq steal. Idle is
    /// idle + iowait. guest and guest_nice are already part of user and nice, so they are not added.
    /// </summary>
    public static bool TryParseCpu(ReadOnlySpan<byte> stat, out CpuTimes times)
    {
        times = default;
        if (!stat.StartsWith("cpu "u8))
        {
            return false;
        }

        var line = FirstLine(stat)[4..];
        Span<ulong> fields = stackalloc ulong[8];
        var count = 0;
        while (count < fields.Length && TryReadNumber(ref line, out fields[count]))
        {
            count++;
        }

        // Kernels since 2.6.11 report at least eight fields. Fewer means the line is not the expected format.
        if (count < 4)
        {
            return false;
        }

        ulong total = 0;
        foreach (var field in fields[..count])
        {
            total += field;
        }

        times = new CpuTimes(fields[3] + (count > 4 ? fields[4] : 0), total);
        return true;
    }

    /// <summary>MemTotal and MemAvailable of /proc/meminfo in kB.</summary>
    public static bool TryParseMemory(ReadOnlySpan<byte> meminfo, out ulong totalKb, out ulong availableKb)
    {
        totalKb = 0;
        availableKb = 0;
        bool hasTotal = false, hasAvailable = false;
        while (!meminfo.IsEmpty && !(hasTotal && hasAvailable))
        {
            var line = FirstLine(meminfo);
            meminfo = meminfo[Math.Min(line.Length + 1, meminfo.Length)..];
            if (line.StartsWith("MemTotal:"u8))
            {
                var rest = line["MemTotal:"u8.Length..];
                hasTotal = TryReadNumber(ref rest, out totalKb);
            }
            else if (line.StartsWith("MemAvailable:"u8))
            {
                var rest = line["MemAvailable:"u8.Length..];
                hasAvailable = TryReadNumber(ref rest, out availableKb);
            }
        }

        return hasTotal && hasAvailable;
    }

    /// <summary>
    /// Sums the receive and transmit byte counters of /proc/net/dev over all interfaces except
    /// <c>lo</c>. Receive bytes are the first field after the colon, transmit bytes the ninth.
    /// </summary>
    public static bool TryParseNetwork(ReadOnlySpan<byte> netDev, out ulong rxBytes, out ulong txBytes)
    {
        rxBytes = 0;
        txBytes = 0;
        var lineNumber = 0;
        Span<ulong> values = stackalloc ulong[9];
        while (!netDev.IsEmpty)
        {
            var line = FirstLine(netDev);
            netDev = netDev[Math.Min(line.Length + 1, netDev.Length)..];
            if (lineNumber++ < 2 || line.IsEmpty)
            {
                // Two header lines.
                continue;
            }

            var colon = line.IndexOf((byte)':');
            if (colon < 0)
            {
                return false;
            }

            if (line[..colon].Trim((byte)' ').SequenceEqual("lo"u8))
            {
                continue;
            }

            var fields = line[(colon + 1)..];
            for (var i = 0; i < values.Length; i++)
            {
                if (!TryReadNumber(ref fields, out values[i]))
                {
                    return false;
                }
            }

            rxBytes += values[0];
            txBytes += values[8];
        }

        return lineNumber >= 2;
    }

    private static ReadOnlySpan<byte> FirstLine(ReadOnlySpan<byte> text)
    {
        var end = text.IndexOf((byte)'\n');
        return end < 0 ? text : text[..end];
    }

    /// <summary>Skips spaces, reads one unsigned decimal number, and advances past it.</summary>
    private static bool TryReadNumber(ref ReadOnlySpan<byte> text, out ulong value)
    {
        text = text.TrimStart((byte)' ');
        if (!Utf8Parser.TryParse(text, out value, out var consumed) || consumed == 0)
        {
            return false;
        }

        text = text[consumed..];
        return true;
    }
}
