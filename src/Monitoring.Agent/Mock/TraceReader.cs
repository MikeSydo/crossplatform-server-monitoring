using System.Globalization;
using System.IO.Compression;
using Monitoring.Shared.Metrics;

namespace Monitoring.Agent.Mock;

/// <summary>
/// Reads a trace CSV written by <see cref="TraceExporter"/> or the agent's <c>TraceRecorder</c>
/// (<c>metric,timestamp,value</c>), plain or gzip-compressed (<c>.gz</c>).
/// </summary>
public static class TraceReader
{
    public static (MetricKind Kind, MetricPoint[] Points)[] Read(string path)
    {
        using var file = File.OpenRead(path);
        using Stream input = path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
            ? new GZipStream(file, CompressionMode.Decompress)
            : file;
        using var reader = new StreamReader(input, bufferSize: 1 << 16);
        return Read(reader);
    }

    public static (MetricKind Kind, MetricPoint[] Points)[] Read(TextReader reader)
    {
        var header = reader.ReadLine();
        if (header?.Trim() != "metric,timestamp,value")
        {
            throw new InvalidDataException("A trace starts with the header 'metric,timestamp,value'.");
        }

        var series = new Dictionary<MetricKind, List<MetricPoint>>();
        var lineNumber = 1;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            if (line.Length == 0)
            {
                continue;
            }

            var (kind, point) = ParseLine(line, lineNumber);
            if (!series.TryGetValue(kind, out var points))
            {
                series[kind] = points = new List<MetricPoint>(1 << 16);
            }

            points.Add(point);
        }

        // The agent writes the series interleaved by tick, the mock exporter one after another. Each series must increase.
        return series
            .OrderBy(pair => pair.Key)
            .Select(pair => (pair.Key, SortedUnique(pair.Value)))
            .ToArray();
    }

    private static (MetricKind Kind, MetricPoint Point) ParseLine(string line, int lineNumber)
    {
        var span = line.AsSpan();
        var first = span.IndexOf(',');
        var second = first < 0 ? -1 : span[(first + 1)..].IndexOf(',') + first + 1;
        if (first < 0 || second <= first
            || !byte.TryParse(span[..first], NumberStyles.None, CultureInfo.InvariantCulture, out var kind)
            || !Enum.IsDefined((MetricKind)kind)
            || !long.TryParse(span[(first + 1)..second], NumberStyles.Integer, CultureInfo.InvariantCulture, out var timestamp)
            || !double.TryParse(span[(second + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            throw new InvalidDataException($"Line {lineNumber} of the trace is not 'metric,timestamp,value'.");
        }

        return ((MetricKind)kind, new MetricPoint(timestamp, value));
    }

    private static MetricPoint[] SortedUnique(List<MetricPoint> points)
    {
        var sorted = points.ToArray();
        for (var i = 1; i < sorted.Length; i++)
        {
            if (sorted[i].Timestamp <= sorted[i - 1].Timestamp)
            {
                Array.Sort(sorted, (a, b) => a.Timestamp.CompareTo(b.Timestamp));
                break;
            }
        }

        var unique = new List<MetricPoint>(sorted.Length);
        foreach (var point in sorted)
        {
            // The pipeline drops a non-finite value, so it is not part of the signal either.
            if (double.IsFinite(point.Value) && (unique.Count == 0 || point.Timestamp > unique[^1].Timestamp))
            {
                unique.Add(point);
            }
        }

        return [.. unique];
    }
}
