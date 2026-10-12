using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Tests.Unit.Protocol;

public class BatchEnvelopeTests
{
    private static readonly Guid HostId = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid BatchId = Guid.Parse("0192f0aa-1111-7222-8333-444455556666");

    private static byte[] Build(int seriesCount, AlgorithmId algorithm = AlgorithmId.Raw, int pointsPerSeries = 3)
    {
        var streamLength = pointsPerSeries * ProtocolConstants.RawPointSize;
        var buffer = new byte[ProtocolConstants.HeaderSize
            + seriesCount * (ProtocolConstants.SeriesSectionSize + streamLength)];
        var writer = new BatchEnvelopeWriter(buffer, new BatchHeader(algorithm, HostId, BatchId, (byte)seriesCount));

        for (var s = 0; s < seriesCount; s++)
        {
            var stream = new byte[streamLength];
            for (var p = 0; p < pointsPerSeries; p++)
            {
                RawPointCodec.Write(stream.AsSpan(p * ProtocolConstants.RawPointSize), new MetricPoint(100 + p, s + p * 0.5));
            }

            var section = new SeriesSection((MetricKind)(s + 1), 0f, (ushort)pointsPerSeries, (ushort)pointsPerSeries, (ushort)(s % 3), (ushort)streamLength);
            Assert.True(writer.TryAddSeries(section, stream));
        }

        Assert.True(writer.IsComplete);
        Assert.Equal(buffer.Length, writer.Length);
        return buffer;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    public void RoundTrip_PreservesHeaderSectionsAndStreams(int seriesCount)
    {
        var body = Build(seriesCount);

        Assert.Equal(EnvelopeError.None, BatchEnvelopeReader.TryCreate(body, out var reader));
        Assert.Equal(new BatchHeader(AlgorithmId.Raw, HostId, BatchId, (byte)seriesCount), reader.Header);

        for (var s = 0; s < seriesCount; s++)
        {
            Assert.True(reader.HasNext);
            Assert.Equal(EnvelopeError.None, reader.TryReadNext(out var section, out var stream));
            Assert.Equal((MetricKind)(s + 1), section.Kind);
            Assert.Equal(3, section.RawCount);
            Assert.Equal(3, section.KnotCount);
            Assert.Equal(s % 3, section.AnchorCount);
            Assert.Equal(48, stream.Length);
            Assert.Equal(new MetricPoint(101, s + 0.5), RawPointCodec.Read(stream[ProtocolConstants.RawPointSize..]));
        }

        Assert.False(reader.HasNext);
        Assert.Equal(EnvelopeError.None, reader.Finish());
    }

    [Fact]
    public void ZeroSeries_IsExactlyTheHeader()
    {
        var body = Build(0);

        Assert.Equal(ProtocolConstants.HeaderSize, body.Length);
        Assert.Equal(EnvelopeError.None, BatchEnvelopeReader.TryCreate(body, out var reader));
        Assert.False(reader.HasNext);
        Assert.Equal(EnvelopeError.None, reader.Finish());
    }

    [Fact]
    public void Header_UsesRfc4122ByteOrder()
    {
        var body = Build(0);

        Assert.Equal("MS"u8.ToArray(), body[..2]);
        Assert.Equal(Convert.FromHexString("11111111222233334444555555555555"), body[4..20]);
        Assert.Equal(Convert.FromHexString("0192f0aa111172228333444455556666"), body[20..36]);
    }

    [Fact]
    public void BadMagic_IsRejected()
    {
        var body = Build(1);
        body[0] = (byte)'X';

        Assert.Equal(EnvelopeError.BadMagic, BatchEnvelopeReader.TryCreate(body, out _));
    }

    [Fact]
    public void UnknownVersion_IsRejected()
    {
        var body = Build(1);
        body[2] = ProtocolConstants.Version + 1;

        Assert.Equal(EnvelopeError.UnsupportedVersion, BatchEnvelopeReader.TryCreate(body, out _));
    }

    [Fact]
    public void UnknownAlgorithm_IsRejected()
    {
        var body = Build(1);
        body[3] = (byte)AlgorithmId.Gorilla + 1;

        Assert.Equal(EnvelopeError.UnknownAlgorithm, BatchEnvelopeReader.TryCreate(body, out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(ProtocolConstants.HeaderSize - 1)]
    public void TruncatedHeader_IsRejected(int length)
    {
        var body = Build(1)[..length];

        Assert.Equal(EnvelopeError.TooShort, BatchEnvelopeReader.TryCreate(body, out _));
    }

    [Fact]
    public void TruncatedSection_IsRejected()
    {
        var body = Build(1)[..(ProtocolConstants.HeaderSize + ProtocolConstants.SeriesSectionSize - 1)];

        Assert.Equal(EnvelopeError.None, BatchEnvelopeReader.TryCreate(body, out var reader));
        Assert.Equal(EnvelopeError.TruncatedSection, reader.TryReadNext(out _, out _));
    }

    [Fact]
    public void MissingSection_IsRejected()
    {
        var body = Build(2)[..(ProtocolConstants.HeaderSize + ProtocolConstants.SeriesSectionSize + 48)];

        Assert.Equal(EnvelopeError.None, BatchEnvelopeReader.TryCreate(body, out var reader));
        Assert.Equal(EnvelopeError.None, reader.TryReadNext(out _, out _));
        Assert.Equal(EnvelopeError.TruncatedSection, reader.TryReadNext(out _, out _));
    }

    [Fact]
    public void StreamLengthBeyondBody_IsRejected()
    {
        var body = Build(1)[..^1];

        Assert.Equal(EnvelopeError.None, BatchEnvelopeReader.TryCreate(body, out var reader));
        Assert.Equal(EnvelopeError.StreamBeyondBody, reader.TryReadNext(out _, out _));
    }

    [Fact]
    public void TrailingBytes_AreRejected()
    {
        var body = Build(1).Concat(new byte[] { 0 }).ToArray();

        Assert.Equal(EnvelopeError.None, BatchEnvelopeReader.TryCreate(body, out var reader));
        Assert.Equal(EnvelopeError.None, reader.TryReadNext(out _, out _));
        Assert.Equal(EnvelopeError.TrailingBytes, reader.Finish());
    }

    [Fact]
    public void SeriesCountAboveActualSections_IsRejected()
    {
        var body = Build(1);
        body[36] = 2;

        Assert.Equal(EnvelopeError.None, BatchEnvelopeReader.TryCreate(body, out var reader));
        Assert.Equal(EnvelopeError.None, reader.TryReadNext(out _, out _));
        Assert.Equal(EnvelopeError.TruncatedSection, reader.TryReadNext(out _, out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(255)]
    public void UnknownMetricKind_IsRejected(byte kind)
    {
        var body = Build(1);
        body[ProtocolConstants.HeaderSize] = kind;

        Assert.Equal(EnvelopeError.None, BatchEnvelopeReader.TryCreate(body, out var reader));
        Assert.Equal(EnvelopeError.UnknownMetricKind, reader.TryReadNext(out _, out _));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(-1f)]
    public void InvalidEpsilon_IsRejected(float epsilon)
    {
        var body = Build(1);
        BitConverter.TryWriteBytes(body.AsSpan(ProtocolConstants.HeaderSize + 1, 4), epsilon);

        Assert.Equal(EnvelopeError.None, BatchEnvelopeReader.TryCreate(body, out var reader));
        Assert.Equal(EnvelopeError.InvalidEpsilon, reader.TryReadNext(out _, out _));
    }

    [Fact]
    public void Writer_RejectsStreamLengthMismatchAndOverflow()
    {
        var buffer = new byte[ProtocolConstants.HeaderSize + ProtocolConstants.SeriesSectionSize + 16];
        var writer = new BatchEnvelopeWriter(buffer, new BatchHeader(AlgorithmId.Raw, HostId, BatchId, 1));
        var section = new SeriesSection(MetricKind.CpuUsage, 0f, 1, 1, 0, 16);

        Assert.False(writer.TryAddSeries(section, new byte[15]));
        Assert.True(writer.TryAddSeries(section, new byte[16]));
        Assert.False(writer.TryAddSeries(section, new byte[16]));
    }

    [Fact]
    public void Writer_RejectsStreamThatDoesNotFitBuffer()
    {
        var buffer = new byte[ProtocolConstants.HeaderSize + ProtocolConstants.SeriesSectionSize + 15];
        var writer = new BatchEnvelopeWriter(buffer, new BatchHeader(AlgorithmId.Raw, HostId, BatchId, 1));

        Assert.False(writer.TryAddSeries(new SeriesSection(MetricKind.CpuUsage, 0f, 1, 1, 0, 16), new byte[16]));
    }

    [Theory]
    [InlineData(3, 3, EnvelopeError.None)]
    [InlineData(3, 4, EnvelopeError.InvalidAnchorCount)]
    [InlineData(3, 65535, EnvelopeError.InvalidAnchorCount)]
    public void AnchorCountAboveKnotCount_IsRejected(ushort knots, ushort anchors, EnvelopeError expected)
    {
        var body = Build(1);
        BitConverter.TryWriteBytes(body.AsSpan(ProtocolConstants.HeaderSize + 7, 2), knots);
        BitConverter.TryWriteBytes(body.AsSpan(ProtocolConstants.HeaderSize + 9, 2), anchors);

        Assert.Equal(EnvelopeError.None, BatchEnvelopeReader.TryCreate(body, out var reader));
        Assert.Equal(expected, reader.TryReadNext(out _, out _));
    }

    [Fact]
    public void SeriesSection_HasFixedLayoutWithAnchorCountBeforeStreamLength()
    {
        var buffer = new byte[ProtocolConstants.SeriesSectionSize];
        SeriesSection.Write(buffer, new SeriesSection(MetricKind.NetTx, 0f, 0x0102, 0x0304, 0x0506, 0x0708));

        Assert.Equal(13, buffer.Length);
        Assert.Equal(new byte[] { 0x02, 0x01 }, buffer[5..7]);
        Assert.Equal(new byte[] { 0x04, 0x03 }, buffer[7..9]);
        Assert.Equal(new byte[] { 0x06, 0x05 }, buffer[9..11]);
        Assert.Equal(new byte[] { 0x08, 0x07 }, buffer[11..13]);
    }
}
