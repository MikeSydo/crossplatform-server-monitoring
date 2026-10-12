using System.Globalization;
using Monitoring.Shared.Metrics;

namespace Monitoring.Agent.Mock;

/// <summary>Writes the original 1 Hz trace to CSV so research code can compute the reconstruction error against it.</summary>
public static class TraceExporter
{
    public static async Task ExportAsync(
        string path,
        IReadOnlyList<(MetricKind Kind, MetricPoint[] Points)> traces,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        await using var writer = new StreamWriter(path);
        await writer.WriteLineAsync("metric,timestamp,value");
        foreach (var (kind, points) in traces)
        {
            foreach (var point in points)
            {
                // "R" round-trips a double exactly.
                await writer.WriteLineAsync(string.Create(
                    CultureInfo.InvariantCulture, $"{(byte)kind},{point.Timestamp},{point.Value:R}"));
            }
        }
    }
}
