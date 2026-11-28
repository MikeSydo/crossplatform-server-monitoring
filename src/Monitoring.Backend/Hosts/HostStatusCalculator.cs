using Monitoring.Backend.Data.Entities;

namespace Monitoring.Backend.Hosts;

/// <summary>Derives the displayed status at read time. The backend does not know the agent flush interval, so the threshold is a setting.</summary>
public static class HostStatusCalculator
{
    public const string Online = "Online";
    public const string Offline = "Offline";
    public const int DefaultThresholdSeconds = 120;

    public static string Compute(string status, DateTimeOffset? lastSeenAt, DateTimeOffset now, TimeSpan threshold)
    {
        if (status != HostStatus.Active)
        {
            return status;
        }

        return lastSeenAt is { } seen && now - seen <= threshold ? Online : Offline;
    }
}
