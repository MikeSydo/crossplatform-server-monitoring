using System.Globalization;
using Monitoring.Shared.Metrics;

namespace Monitoring.Agent.Pipeline;

/// <summary>
/// Optional local recording of the raw 1 Hz samples (task 2.10), in the CSV format of the mock trace
/// export, so the traffic analysis can compute the reconstruction error on real data. Lines are formatted on the stack
/// and written through the file stream's buffer, so recording does not allocate per sample.
/// </summary>
public sealed class TraceRecorder : IDisposable
{
    private readonly FileStream _stream;

    public TraceRecorder(string path)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        Path = path;
        _stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, bufferSize: 64 * 1024);
        _stream.Write("metric,timestamp,value\n"u8);
    }

    public string Path { get; }

    /// <summary>A new file per agent run, named after the first tick.</summary>
    public static TraceRecorder Create(string directory, long startSeconds) =>
        new(System.IO.Path.Combine(directory, $"agent-trace-{startSeconds}.csv"));

    public void Record(MetricKind kind, long timestamp, double value)
    {
        Span<byte> line = stackalloc byte[96];
        var position = 0;
        ((byte)kind).TryFormat(line, out var written, provider: CultureInfo.InvariantCulture);
        position += written;
        line[position++] = (byte)',';
        timestamp.TryFormat(line[position..], out written, provider: CultureInfo.InvariantCulture);
        position += written;
        line[position++] = (byte)',';

        // "R" round-trips a double exactly, like the mock trace export.
        value.TryFormat(line[position..], out written, "R", CultureInfo.InvariantCulture);
        position += written;
        line[position++] = (byte)'\n';
        _stream.Write(line[..position]);
    }

    public void Flush() => _stream.Flush();

    public void Dispose() => _stream.Dispose();
}
