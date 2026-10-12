namespace Monitoring.Backend.Data.Entities;

public class MetricSeriesEntity
{
    public int Id { get; set; }
    public Guid HostId { get; set; }
    public short MetricKindId { get; set; }
    public string Instance { get; set; } = "";
    public DateTimeOffset? LastKnotTs { get; set; }
    public double? LastKnotValue { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class IngestBatchEntity
{
    public long Id { get; set; }
    public Guid HostId { get; set; }
    public Guid BatchUid { get; set; }
    public short ProtocolVersion { get; set; }
    public short AlgorithmId { get; set; }
    public int PayloadBytes { get; set; }
    public DateTimeOffset? FirstTs { get; set; }
    public DateTimeOffset? LastTs { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
}

/// <summary>Stored sample. <c>Kind</c> is 0 interpolated, 1 knot, 2 anchor (ARCHITECTURE.md section 5).</summary>
public class MetricSampleEntity
{
    public int SeriesId { get; set; }
    public DateTimeOffset Ts { get; set; }
    public double Value { get; set; }
    public short Kind { get; set; }
}

public class BatchSeriesEntity
{
    public int SeriesId { get; set; }
    public long BatchId { get; set; }
    public double Epsilon { get; set; }
    public int RawPointCount { get; set; }
    public int KnotCount { get; set; }
    public int AnchorCount { get; set; }
    public int EncodedBytes { get; set; }
}
