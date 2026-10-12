using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Tests.Unit.Protocol;

public class RawPointCodecTests
{
    public static TheoryData<long, double> Points => new()
    {
        { 0L, 0.0 },
        { 1_710_000_000L, 45.2 },
        { long.MaxValue, double.MaxValue },
        { -1L, double.Epsilon },
        { 1_710_000_001L, double.PositiveInfinity },
        { 1_710_000_002L, double.NegativeInfinity },
        { 1_710_000_003L, -0.0 },
    };

    [Theory]
    [MemberData(nameof(Points))]
    public void RoundTrip_PreservesBits(long timestamp, double value)
    {
        Span<byte> buffer = stackalloc byte[ProtocolConstants.RawPointSize];

        RawPointCodec.Write(buffer, new MetricPoint(timestamp, value));
        var read = RawPointCodec.Read(buffer);

        Assert.Equal(timestamp, read.Timestamp);
        Assert.Equal(BitConverter.DoubleToInt64Bits(value), BitConverter.DoubleToInt64Bits(read.Value));
    }

    [Fact]
    public void RoundTrip_PreservesNaNPayload()
    {
        var nan = BitConverter.Int64BitsToDouble(0x7FF8_0000_0000_1234);
        Span<byte> buffer = stackalloc byte[ProtocolConstants.RawPointSize];

        RawPointCodec.Write(buffer, new MetricPoint(5, nan));

        Assert.Equal(0x7FF8_0000_0000_1234, BitConverter.DoubleToInt64Bits(RawPointCodec.Read(buffer).Value));
    }

    [Fact]
    public void Write_UsesLittleEndianLayout()
    {
        Span<byte> buffer = stackalloc byte[ProtocolConstants.RawPointSize];

        RawPointCodec.Write(buffer, new MetricPoint(0x0102, 1.0));

        Assert.Equal(0x02, buffer[0]);
        Assert.Equal(0x01, buffer[1]);
        Assert.Equal(0xF0, buffer[14]);
        Assert.Equal(0x3F, buffer[15]);
    }

    [Theory]
    [InlineData(0, true, 0)]
    [InlineData(16, true, 1)]
    [InlineData(480, true, 30)]
    [InlineData(17, false, 1)]
    [InlineData(15, false, 0)]
    public void TryGetCount_RequiresWholePoints(int length, bool valid, int count)
    {
        var result = RawPointCodec.TryGetCount(new byte[length], out var actual);

        Assert.Equal(valid, result);
        Assert.Equal(count, actual);
    }
}
