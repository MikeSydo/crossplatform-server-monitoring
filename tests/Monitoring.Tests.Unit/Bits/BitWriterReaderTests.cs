using Monitoring.Shared.Bits;

namespace Monitoring.Tests.Unit.Bits;

public class BitWriterReaderTests
{
    public static TheoryData<int> Widths => new(Enumerable.Range(1, 64));

    private static ulong Mask(int width) => width == 64 ? ulong.MaxValue : (1UL << width) - 1;

    // A fixed pattern with the top and bottom bit of the width set, so a shifted or clipped value is noticed.
    private static ulong Pattern(int width) => ((0x9E3779B97F4A7C15UL >> (64 - width)) | (1UL << (width - 1)) | 1UL) & Mask(width);

    [Theory]
    [MemberData(nameof(Widths))]
    public void EveryWidth_RoundTripsAtEveryBitOffset(int width)
    {
        var value = Pattern(width);
        for (var offset = 0; offset < 8; offset++)
        {
            var buffer = new byte[10];
            var writer = new BitWriter(buffer);
            if (offset > 0)
            {
                Assert.True(writer.TryWriteBits(Mask(offset), offset));
            }

            Assert.True(writer.TryWriteBits(value, width));
            Assert.True(writer.TryWriteBits(0b101, 3));
            Assert.Equal(offset + width + 3, writer.BitPosition);

            var reader = new BitReader(buffer);
            if (offset > 0)
            {
                Assert.True(reader.TryReadBits(offset, out var prefix));
                Assert.Equal(Mask(offset), prefix);
            }

            Assert.True(reader.TryReadBits(width, out var read));
            Assert.Equal(value, read);
            Assert.True(reader.TryReadBits(3, out var suffix));
            Assert.Equal(0b101UL, suffix);
            Assert.Equal(offset + width + 3, reader.BitPosition);
        }
    }

    [Fact]
    public void Bits_AreWrittenMostSignificantFirst()
    {
        var buffer = new byte[2];
        var writer = new BitWriter(buffer);

        Assert.True(writer.TryWriteBits(1, 1));
        Assert.True(writer.TryWriteBits(0b01, 2));
        Assert.True(writer.TryWriteBits(0xFF, 8));

        Assert.Equal(new byte[] { 0b1011_1111, 0b1110_0000 }, buffer);
        Assert.Equal(11, writer.BitPosition);
        Assert.Equal(2, writer.ByteLength);
        Assert.Equal(5, writer.RemainingBits);
    }

    [Fact]
    public void BitsAboveTheCount_AreIgnored()
    {
        var buffer = new byte[1];
        var writer = new BitWriter(buffer);

        Assert.True(writer.TryWriteBits(0xFFFF, 4));
        Assert.True(writer.TryWriteBits(ulong.MaxValue << 4, 4));

        Assert.Equal(0xF0, buffer[0]);
    }

    [Fact]
    public void MixedWidths_RoundTripAcrossByteAndWordBoundaries()
    {
        var random = new Random(20261012);
        var widths = new int[400];
        var values = new ulong[widths.Length];
        var buffer = new byte[widths.Length * 8];
        var writer = new BitWriter(buffer);
        for (var i = 0; i < widths.Length; i++)
        {
            widths[i] = random.Next(1, 65);
            values[i] = (ulong)random.NextInt64(long.MinValue, long.MaxValue) & Mask(widths[i]);
            Assert.True(writer.TryWriteBits(values[i], widths[i]));
        }

        Assert.Equal(widths.Sum(), writer.BitPosition);

        var reader = new BitReader(buffer.AsSpan(0, writer.ByteLength));
        for (var i = 0; i < widths.Length; i++)
        {
            Assert.True(reader.TryReadBits(widths[i], out var value));
            Assert.Equal(values[i], value);
        }

        Assert.True(reader.RemainingBits < 8);
    }

    [Fact]
    public void WriterCreatedAtABitPosition_ContinuesTheSameStream()
    {
        var buffer = new byte[4];
        var first = new BitWriter(buffer);
        Assert.True(first.TryWriteBits(0b10110, 5));

        var second = new BitWriter(buffer, first.BitPosition);
        Assert.True(second.TryWriteBits(0x3A7, 10));
        Assert.Equal(15, second.BitPosition);

        var reader = new BitReader(buffer);
        Assert.True(reader.TryReadBits(5, out var head));
        Assert.True(reader.TryReadBits(10, out var tail));
        Assert.Equal(0b10110UL, head);
        Assert.Equal(0x3A7UL, tail);
    }

    [Fact]
    public void WriteThatDoesNotFit_ReturnsFalseAndWritesNothing()
    {
        var buffer = new byte[2];
        var writer = new BitWriter(buffer);
        Assert.True(writer.TryWriteBits(0, 10));

        Assert.False(writer.TryWriteBits(Mask(7), 7));

        Assert.Equal(10, writer.BitPosition);
        Assert.Equal(new byte[2], buffer);
        Assert.True(writer.TryWriteBits(Mask(6), 6));
        Assert.Equal(0, writer.RemainingBits);
        Assert.False(writer.TryWriteBits(1, 1));
    }

    [Fact]
    public void ReadPastTheEnd_ReturnsFalseAndConsumesNothing()
    {
        var reader = new BitReader([0xAB, 0xCD]);
        Assert.True(reader.TryReadBits(12, out var head));
        Assert.Equal(0xABCUL, head);

        Assert.False(reader.TryReadBits(5, out _));

        Assert.Equal(12, reader.BitPosition);
        Assert.True(reader.TryReadBits(4, out var tail));
        Assert.Equal(0xDUL, tail);
        Assert.False(reader.TryReadBit(out _));
    }

    [Fact]
    public void EmptyBuffer_HasNothingToReadOrWrite()
    {
        var reader = new BitReader([]);
        Assert.False(reader.TryReadBit(out _));

        var writer = new BitWriter([]);
        Assert.False(writer.TryWriteBits(1, 1));
        Assert.Equal(0, writer.ByteLength);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65)]
    public void CountOutsideOneToSixtyFour_Throws(int count)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            var writer = new BitWriter(new byte[16]);
            writer.TryWriteBits(0, count);
        });
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            var reader = new BitReader(new byte[16]);
            reader.TryReadBits(count, out _);
        });
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(17)]
    public void StartPositionOutsideTheBuffer_Throws(int bitPosition)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            _ = new BitWriter(new byte[2], bitPosition);
        });
    }
}
