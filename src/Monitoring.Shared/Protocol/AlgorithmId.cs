namespace Monitoring.Shared.Protocol;

/// <summary>Algorithm IDs, equal to <c>telemetry.codec_algorithm.id</c> (TELEMETRY_PIPELINE.md section 6).</summary>
public enum AlgorithmId : byte
{
    Raw = 0,
    Swing = 1,
    Deadband = 2,
    Gorilla = 3,
}
