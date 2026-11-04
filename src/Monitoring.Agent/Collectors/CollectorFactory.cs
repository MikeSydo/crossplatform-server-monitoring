using System.Runtime.Versioning;
using Monitoring.Agent.Collectors.Linux;
using Monitoring.Agent.Collectors.Windows;

namespace Monitoring.Agent.Collectors;

public static class CollectorFactory
{
    /// <summary>
    /// The collectors of the current OS, one per source. A collector whose source is not available (for
    /// example disabled Windows performance counters) is logged and left out, so the other metrics keep
    /// flowing. Its series then produces no samples.
    /// </summary>
    public static IReadOnlyList<IMetricCollector> CreateForCurrentOs(ILogger logger)
    {
        Func<IMetricCollector>[] factories = OperatingSystem.IsLinux() ? Linux()
            : OperatingSystem.IsWindows() ? Windows()
            : throw new PlatformNotSupportedException("The agent supports Linux and Windows.");

        var collectors = new List<IMetricCollector>(factories.Length);
        foreach (var factory in factories)
        {
            try
            {
                collectors.Add(factory());
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "A metric collector could not be started and is left out.");
            }
        }

        return collectors;
    }

    [SupportedOSPlatform("linux")]
    private static Func<IMetricCollector>[] Linux() =>
        [() => new LinuxCpuCollector(), () => new LinuxMemoryCollector(), () => new LinuxNetworkCollector(), Disk];

    [SupportedOSPlatform("windows")]
    private static Func<IMetricCollector>[] Windows() =>
        [() => new WindowsCpuCollector(), () => new WindowsMemoryCollector(), () => new WindowsNetworkCollector(), Disk];

    private static IMetricCollector Disk() => new DiskCollector(DiskCollector.SystemRoot());
}
