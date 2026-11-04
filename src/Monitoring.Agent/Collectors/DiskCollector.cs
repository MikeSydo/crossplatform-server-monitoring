using Monitoring.Shared.Metrics;

namespace Monitoring.Agent.Collectors;

/// <summary>
/// <c>disk.used</c> in percent of the system volume through <see cref="DriveInfo"/>: the root file
/// system on Linux, the system drive on Windows. Each property read queries the OS again.
/// </summary>
public sealed class DiskCollector(string rootPath) : IMetricCollector
{
    private readonly DriveInfo _drive = new(rootPath);

    public int MaxSamples => 1;

    public static string SystemRoot() =>
        OperatingSystem.IsWindows() ? Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\" : "/";

    public int Collect(Span<CollectedSample> destination)
    {
        if (!_drive.IsReady || !MetricMath.TryUsedPercent((ulong)_drive.TotalSize, (ulong)_drive.TotalFreeSpace, out var percent))
        {
            return 0;
        }

        destination[0] = new CollectedSample(MetricKind.DiskUsed, percent);
        return 1;
    }

    public void Dispose()
    {
    }
}
