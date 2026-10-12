namespace Monitoring.Shared.Contracts;

// TODO(phase 2): remove with the dev host seeding (GOAL.md task 2.8). Real hosts come from enrollment.
/// <summary>Fixed IDs of the two development hosts used by the phase 1 mock feeder.</summary>
public static class DevHosts
{
    public static readonly Guid Raw = Guid.Parse("0d3b7a10-0000-4000-8000-000000000001");
    public static readonly Guid Optimized = Guid.Parse("0d3b7a10-0000-4000-8000-000000000002");
}
