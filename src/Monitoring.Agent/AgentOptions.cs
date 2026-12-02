using Monitoring.Agent.Credentials;
using Monitoring.Agent.Pipeline;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Agent;

/// <summary>
/// The <c>Agent</c> configuration section (ARCHITECTURE.md section 6). The token is never configured
/// here: it comes from the credential store in the state directory.
/// </summary>
public sealed class AgentOptions
{
    public const string Section = "Agent";

    /// <summary>Overrides the server URL stored at enrollment.</summary>
    public string? ServerUrl { get; set; }

    /// <summary>Token, outbox, and default trace location. Relative paths resolve against the agent directory.</summary>
    public string? StateDirectory { get; set; }

    public int FlushSeconds { get; set; } = 30;

    /// <summary>swing, deadband, gorilla (pass-through), or raw (16 bytes per point to the raw endpoint, decision A38).</summary>
    public string Filter { get; set; } = "swing";

    public EpsilonOptions Epsilon { get; set; } = new();

    /// <summary>sqlite (durable) or memory.</summary>
    public string Outbox { get; set; } = "sqlite";

    /// <summary>Most batches the outbox keeps. 20000 batches are about a week at a 30 s flush.</summary>
    public int OutboxCapacity { get; set; } = 20_000;

    /// <summary>When set, raw 1 Hz samples are recorded to CSV files in this directory (task 2.10).</summary>
    public string? TraceDirectory { get; set; }

    public AlgorithmId Algorithm => FilterFactory.TryParse(Filter, out var algorithm)
        ? algorithm
        : throw new InvalidOperationException($"Unknown filter '{Filter}'.");

    public bool UsesSqliteOutbox => string.Equals(Outbox, "sqlite", StringComparison.OrdinalIgnoreCase);

    public string ResolveStateDirectory() => Resolve(StateDirectory ?? AgentDirectories.DefaultStateDirectory());

    public string? ResolveTraceDirectory() => TraceDirectory is null ? null : Resolve(TraceDirectory);

    /// <summary>Configuration errors, empty when the options are usable.</summary>
    public IEnumerable<string> Validate()
    {
        if (ServerUrl is not null && !Uri.TryCreate(ServerUrl, UriKind.Absolute, out _))
        {
            yield return "Agent:ServerUrl must be an absolute URL.";
        }

        if (FlushSeconds is < 10 or > 30)
        {
            yield return "Agent:FlushSeconds must be between 10 and 30.";
        }

        if (!FilterFactory.TryParse(Filter, out _))
        {
            yield return "Agent:Filter must be swing, deadband, gorilla, or raw.";
        }

        if (!UsesSqliteOutbox && !string.Equals(Outbox, "memory", StringComparison.OrdinalIgnoreCase))
        {
            yield return "Agent:Outbox must be sqlite or memory.";
        }

        if (OutboxCapacity < 1)
        {
            yield return "Agent:OutboxCapacity must be positive.";
        }

        foreach (var kind in Enum.GetValues<MetricKind>())
        {
            var epsilon = Epsilon.For(kind);
            if (!float.IsFinite(epsilon) || epsilon < 0)
            {
                yield return $"Agent:Epsilon for {kind} must be finite and not negative.";
            }
        }
    }

    private static string Resolve(string path) => Path.GetFullPath(path, AppContext.BaseDirectory);
}

/// <summary>Error bound per metric in the metric's unit: percent for CPU, memory, and disk, bytes per second for network.</summary>
public sealed class EpsilonOptions
{
    public float Cpu { get; set; } = 0.5f;
    public float Mem { get; set; } = 0.1f;
    public float Disk { get; set; } = 0.05f;
    public float Net { get; set; } = 1000f;

    public float For(MetricKind kind) => kind switch
    {
        MetricKind.CpuUsage => Cpu,
        MetricKind.MemUsed => Mem,
        MetricKind.DiskUsed => Disk,
        _ => Net,
    };
}
