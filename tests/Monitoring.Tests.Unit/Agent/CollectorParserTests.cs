using System.Text;
using Monitoring.Agent.Collectors;
using Monitoring.Agent.Collectors.Linux;
using Monitoring.Agent.Collectors.Windows;

namespace Monitoring.Tests.Unit.Agent;

/// <summary>/proc parsers and the counter math behind the collectors, on fixtures (task 2.2 and 2.3).</summary>
public class CollectorParserTests
{
    private const string Stat = """
        cpu  4705 356 584 3699176 23060 0 277 0 0 0
        cpu0 1393 280 260 914999 9450 0 128 0 0 0
        intr 114930548 113199788 3 0 5 263 0 4 [...]
        ctxt 1990473
        """;

    private const string Meminfo = """
        MemTotal:       16303428 kB
        MemFree:         1223456 kB
        MemAvailable:    8151714 kB
        Buffers:          456789 kB
        """;

    private const string NetDev = """
        Inter-|   Receive                                                |  Transmit
         face |bytes    packets errs drop fifo frame compressed multicast|bytes    packets errs drop fifo colls carrier compressed
            lo: 9999999    1000    0    0    0     0          0         0  9999999    1000    0    0    0     0       0          0
          eth0: 1000000    2000    0    0    0     0          0         0   500000    1500    0    0    0     0       0          0
        wlan0:    2000      20    0    0    0     0          0         0     3000      30    0    0    0     0       0          0
        """;

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text.ReplaceLineEndings("\n"));

    [Fact]
    public void Cpu_ParsesTheAggregateLine_IdleIncludesIoWait()
    {
        Assert.True(ProcParsers.TryParseCpu(Ascii(Stat), out var times));

        Assert.Equal(new CpuTimes(3699176 + 23060, 4705 + 356 + 584 + 3699176 + 23060 + 0 + 277 + 0), times);
    }

    [Theory]
    [InlineData("cpu0 1 2 3 4\n")]
    [InlineData("intr 1 2 3\n")]
    [InlineData("cpu  1 2\n")]
    [InlineData("")]
    public void Cpu_RejectsOtherContent(string content) =>
        Assert.False(ProcParsers.TryParseCpu(Ascii(content), out _));

    [Fact]
    public void Cpu_FirstTickYieldsNoSample_ThenTheBusyShare()
    {
        var first = new CpuTimes(Idle: 900, Total: 1000);
        var second = new CpuTimes(Idle: 960, Total: 1100);

        Assert.True(MetricMath.TryCpuUsage(first, second, out var percent));
        Assert.Equal(40, percent, 9);
    }

    [Fact]
    public void Cpu_ZeroElapsedTime_OrCounterReset_YieldsNoSample()
    {
        var current = new CpuTimes(900, 1000);

        Assert.False(MetricMath.TryCpuUsage(current, current, out _));
        Assert.False(MetricMath.TryCpuUsage(current, new CpuTimes(10, 20), out _));
        Assert.False(MetricMath.TryCpuUsage(current, new CpuTimes(800, 1100), out _));
    }

    [Fact]
    public void Memory_ParsesTotalAndAvailable()
    {
        Assert.True(ProcParsers.TryParseMemory(Ascii(Meminfo), out var total, out var available));
        Assert.Equal((16303428UL, 8151714UL), (total, available));

        Assert.True(MetricMath.TryUsedPercent(total, available, out var percent));
        Assert.Equal(50.0, percent, 3);
    }

    [Fact]
    public void Memory_WithoutMemAvailable_IsRejected() =>
        Assert.False(ProcParsers.TryParseMemory(Ascii("MemTotal: 100 kB\nMemFree: 50 kB\n"), out _, out _));

    [Theory]
    [InlineData(0UL, 0UL)]
    [InlineData(100UL, 101UL)]
    public void UsedPercent_RejectsImpossibleTotals(ulong total, ulong available) =>
        Assert.False(MetricMath.TryUsedPercent(total, available, out _));

    [Fact]
    public void Network_SumsEveryInterfaceExceptLoopback()
    {
        Assert.True(ProcParsers.TryParseNetwork(Ascii(NetDev), out var rx, out var tx));

        Assert.Equal((1_002_000UL, 503_000UL), (rx, tx));
    }

    [Fact]
    public void Network_WithOnlyHeaders_IsZero()
    {
        var headers = string.Join('\n', NetDev.ReplaceLineEndings("\n").Split('\n').Take(2)) + "\n";

        Assert.True(ProcParsers.TryParseNetwork(Ascii(headers), out var rx, out var tx));
        Assert.Equal((0UL, 0UL), (rx, tx));
    }

    [Fact]
    public void Network_TruncatedLine_IsRejected()
    {
        var truncated = string.Join('\n', NetDev.ReplaceLineEndings("\n").Split('\n').Take(3)) + "\n  eth0: 100 2\n";

        Assert.False(ProcParsers.TryParseNetwork(Ascii(truncated), out _, out _));
    }

    [Fact]
    public void Rate_DividesByTheMeasuredElapsedTime()
    {
        Assert.True(MetricMath.TryRate(1000, 4000, 1.5, out var rate));
        Assert.Equal(2000, rate, 9);
    }

    [Theory]
    [InlineData(5000UL, 4000UL, 1.0)] // reset
    [InlineData(4_294_967_000UL, 200UL, 1.0)] // 32-bit wraparound
    [InlineData(1000UL, 2000UL, 0.0)] // zero elapsed time
    public void Rate_CounterBackwardsOrZeroElapsed_YieldsNoSample(ulong previous, ulong current, double elapsed) =>
        Assert.False(MetricMath.TryRate(previous, current, elapsed, out _));

    [Theory]
    [InlineData(0u, true)]
    [InlineData(1u, true)]
    [InlineData(0xC0000BC6u, false)] // PDH_INVALID_DATA: first collection of a rate counter
    [InlineData(2u, false)]
    public void PdhStatus_AcceptsOnlyValidOrNewData(uint status, bool valid) =>
        Assert.Equal(valid, PdhStatus.IsValidData(status));
}
