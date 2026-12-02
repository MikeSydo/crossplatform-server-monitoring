using System.Globalization;
using System.Text;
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
        // A month of 1 Hz data is about 13 million lines, so the writer gets a large buffer.
        await using var writer = new StreamWriter(path, append: false, new UTF8Encoding(false), bufferSize: 1 << 16);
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
