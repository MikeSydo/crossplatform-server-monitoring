namespace Monitoring.Backend.Data.Entities;

public class MetricKindEntity
{
    public short Id { get; set; }
    public required string Code { get; set; }
    public required string Unit { get; set; }
    public string? Description { get; set; }
}

public class CodecAlgorithmEntity
{
    public short Id { get; set; }
    public required string Code { get; set; }
    public required string Reconstruction { get; set; }
}
