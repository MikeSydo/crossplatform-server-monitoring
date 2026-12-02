using System.Globalization;
using System.Net.Http.Json;
using Monitoring.Agent.Cli;
using Monitoring.Agent.Pipeline;
using Monitoring.Agent.Transport;
using Monitoring.Shared.Contracts;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Agent.Mock;

/// <summary>
/// <c>mock-feed</c>: generates a deterministic trace, exports it to CSV, and sends it twice in
/// flush-sized batches: unchanged to the raw ingest endpoint and through the series pipelines to the
/// optimized one. Time is simulated, so an hour of data is sent in seconds. Each run creates and
/// enrolls two hosts through the development host endpoint (decision A9), named after <c>--name</c>.
/// </summary>
public static class MockFeedCommand
{
    private const string RawPath = BatchSender.RawPath;
    private const string OptimizedPath = BatchSender.OptimizedPath;
    private const long DefaultStart = 1_760_000_000;

    private const string Usage = """
        Usage: mock-feed [--server URL] [--name NAME] [--duration SECONDS]
                         [--flush SECONDS] [--seed N] [--start UNIX_SECONDS] [--out DIRECTORY]
                         [--filter swing|deadband|gorilla] [--profile mixed|idle|load] [--export-only true|false]
                         [--epsilon-cpu E] [--epsilon-mem E] [--epsilon-disk E] [--epsilon-net E]
        Defaults: --server http://localhost:5103, name mock-s<seed>-<UTC time>, 3600 s, 30 s, seed 42,
                  start 1760000000, out analytics/results/traces, filter swing, profile mixed, epsilon 0.5 (cpu),
                  0.1 (mem), 0.05 (disk), 1000 (net). The epsilon defaults are development placeholders.
                  --export-only true writes the trace CSV and sends nothing, so no backend is needed.
                  The hosts are named <name>-raw and <name>-<filter>. The backend must run in Development.
        """;

    public static async Task<int> RunAsync(string[] args, CancellationToken cancellationToken = default)
    {
        if (!TryParse(args, out var options))
        {
            await Console.Error.WriteLineAsync(Usage);
            return 2;
        }

        var generator = new MockTraceGenerator(options.Seed, options.Profile);
        var traces = MockTraceGenerator.Kinds
            .Select(kind => (Kind: kind, Points: generator.Generate(kind, options.Start, options.Duration)))
            .ToArray();

        var file = Path.Combine(options.OutDirectory, TraceFileName(options.Profile, options.Seed, options.Start, options.Duration));
        await TraceExporter.ExportAsync(file, traces, cancellationToken);
        Console.WriteLine($"Exported {traces.Sum(t => t.Points.Length)} points to {file}");
        if (options.ExportOnly)
        {
            return 0;
        }

        using var http = new HttpClient();
        http.BaseAddress = new Uri(options.Server);
        var name = options.Name ?? $"mock-s{options.Seed}-{DateTime.UtcNow:yyyyMMddTHHmmss}";
        var filterName = options.Filter.ToString().ToLowerInvariant();
        var rawHost = await CreateAndEnrollAsync(http, $"{name}-raw", cancellationToken);
        var optimizedHost = await CreateAndEnrollAsync(http, $"{name}-{filterName}", cancellationToken);
        if (rawHost is null || optimizedHost is null)
        {
            return 1;
        }

        Console.WriteLine($"Enrolled hosts {name}-raw and {name}-{filterName}.");
        var raw = await FeedAsync(new BatchSender(http, rawHost.Value.Token), rawHost.Value.HostId, options.Start,
            options.Duration, options.Flush, traces, cancellationToken);
        if (!await ReportAsync("Raw", raw))
        {
            return 1;
        }

        var optimized = await FeedOptimizedAsync(
            new BatchSender(http, optimizedHost.Value.Token), optimizedHost.Value.HostId, options.Filter, options.Epsilons, options.Start,
            options.Duration, options.Flush, traces, cancellationToken);
        return await ReportAsync($"Optimized ({options.Filter})", optimized) ? 0 : 1;
    }

    /// <summary>The mixed profile keeps its original name, so earlier sweep manifests still find their traces.</summary>
    public static string TraceFileName(MockProfile profile, int seed, long start, int duration) => profile == MockProfile.Mixed
        ? $"mock-seed{seed}-start{start}-{duration}s.csv"
        : $"mock-{profile.ToString().ToLowerInvariant()}-seed{seed}-start{start}-{duration}s.csv";

    /// <summary>Sends the traces as consecutive flush windows, oldest first, and stops at the first batch that is not accepted.</summary>
    public static async Task<FeedResult> FeedAsync(
        BatchSender sender,
        Guid hostId,
        long start,
        int duration,
        int flush,
        IReadOnlyList<(MetricKind Kind, MetricPoint[] Points)> traces,
        CancellationToken cancellationToken)
    {
        var cursors = new int[traces.Count];
        long batches = 0, bodyBytes = 0, points = 0;

        for (var offset = 0; offset < duration; offset += flush)
        {
            var windowEnd = start + offset + flush;
            var window = new List<(MetricKind, ReadOnlyMemory<MetricPoint>)>();
            for (var i = 0; i < traces.Count; i++)
            {
                var first = cursors[i];
                while (cursors[i] < traces[i].Points.Length && traces[i].Points[cursors[i]].Timestamp < windowEnd)
                {
                    cursors[i]++;
                }

                window.Add((traces[i].Kind, traces[i].Points.AsMemory(first, cursors[i] - first)));
            }

            if (window.All(s => s.Item2.IsEmpty))
            {
                continue;
            }

            var body = RawBatchAssembler.Build(hostId, Guid.CreateVersion7(), window);
            var result = await sender.SendAsync(RawPath, body, cancellationToken);
            if (result.Outcome != SendOutcome.Accepted)
            {
                return new FeedResult(
                    batches, 
                    points, 
                    bodyBytes, 
                    $"Batch {batches + 1} failed: {result.Outcome} (HTTP {(int?)result.Status}).");
            }

            batches++;
            bodyBytes += body.Length;
            points += window.Sum(s => s.Item2.Length);
        }

        return new FeedResult(batches, points, bodyBytes, null);
    }

    /// <summary>
    /// Runs the traces through one <see cref="SeriesPipeline"/> per series and seals a batch at every flush
    /// window, as the agent does. The open segments are closed after the last window, so every sample is covered.
    /// </summary>
    public static async Task<FeedResult> FeedOptimizedAsync(
        BatchSender sender,
        Guid hostId,
        AlgorithmId algorithm,
        MockEpsilons epsilons,
        long start,
        int duration,
        int flush,
        IReadOnlyList<(MetricKind Kind, MetricPoint[] Points)> traces,
        CancellationToken cancellationToken)
    {
        var pipelines = new SeriesPipeline[traces.Count];
        for (var i = 0; i < traces.Count; i++)
        {
            pipelines[i] = new SeriesPipeline(traces[i].Kind, FilterFactory.Create(algorithm, 
                epsilons.For(traces[i].Kind)));
        }

        try
        {
            var cursors = new int[traces.Count];
            long batches = 0, bodyBytes = 0, points = 0;

            for (var offset = 0; offset < duration; offset += flush)
            {
                var windowEnd = start + offset + flush;
                var isLast = offset + flush >= duration;
                for (var i = 0; i < traces.Count; i++)
                {
                    var trace = traces[i].Points;
                    while (cursors[i] < trace.Length && trace[cursors[i]].Timestamp < windowEnd)
                    {
                        pipelines[i].Add(trace[cursors[i]++]);
                        points++;
                    }

                    if (isLast)
                    {
                        pipelines[i].Complete();
                    }
                }

                var body = BatchAssembler.Seal(algorithm, hostId, 
                    Guid.CreateVersion7(), pipelines);
                if (body is null)
                {
                    continue;
                }

                var result = await sender.SendAsync(OptimizedPath, body, cancellationToken);
                if (result.Outcome != SendOutcome.Accepted)
                {
                    return new FeedResult(
                        batches, 
                        points, 
                        bodyBytes, 
                        $"Batch {batches + 1} " 
                        + $"failed: {result.Outcome} " 
                        + $"(HTTP {(int?)result.Status}).");
                }

                batches++;
                bodyBytes += body.Length;
            }

            return new FeedResult(batches, points, bodyBytes, null);
        }
        finally
        {
            foreach (var pipeline in pipelines)
            {
                pipeline.Dispose();
            }
        }
    }

    public sealed record FeedResult(long Batches, long Points, long BodyBytes, string? Failure);

    /// <summary>Creates a host through the development endpoint and redeems its code. Prints only problem codes.</summary>
    public static async Task<(Guid HostId, string Token)?> CreateAndEnrollAsync(
        HttpClient http, string displayName, CancellationToken cancellationToken)
    {
        using var created = await http.PostAsJsonAsync("/api/hosts", new CreateHostRequest(displayName), cancellationToken);
        if (!created.IsSuccessStatusCode)
        {
            await Console.Error.WriteLineAsync(
                $"Creating host {displayName} failed: {await EnrollmentClient.ProblemCodeAsync(created, cancellationToken)}.");
            return null;
        }

        var host = await created.Content.ReadFromJsonAsync<CreateHostResponse>(cancellationToken);
        var result = await EnrollmentClient.EnrollAsync(http, EnrollCommand.CreateRequest(host!.EnrollmentCode), cancellationToken);
        if (result.Response is not { } enrolled)
        {
            await Console.Error.WriteLineAsync($"Enrolling host {displayName} failed: {result.Error}.");
            return null;
        }

        return (enrolled.HostId, enrolled.Token);
    }

    private static async Task<bool> ReportAsync(string label, FeedResult result)
    {
        if (result.Failure is { } failure)
        {
            await Console.Error.WriteLineAsync($"{label}: {failure}");
            return false;
        }

        Console.WriteLine($"{label}: sent {result.Batches} batches, {result.Points} points, {result.BodyBytes} body bytes.");
        return true;
    }

    private static bool TryParse(string[] args, out Options options)
    {
        options = new Options(
            "http://localhost:5103",
            null,
            3600, 
            30, 
            42, 
            DefaultStart,
            Path.Combine("analytics", "results", "traces"), 
            AlgorithmId.Swing, 
            MockEpsilons.Default,
            MockProfile.Mixed,
            false);
        
        if (args.Length % 2 != 0)
        {
            return false;
        }

        for (var i = 0; i < args.Length; i += 2)
        {
            var value = args[i + 1];
            Options? updated = args[i] switch
            {
                "--server" when Uri.IsWellFormedUriString(value, UriKind.Absolute) => options with { Server = value },
                "--name" when !string.IsNullOrWhiteSpace(value) => options with { Name = value },
                "--duration" when TryPositive(value, out var duration) => options with { Duration = duration },
                "--flush" when TryPositive(value, out var flush) => options with { Flush = flush },
                "--seed" when int.TryParse(value, CultureInfo.InvariantCulture, out var seed) => options with { Seed = seed },
                "--start" when long.TryParse(value, CultureInfo.InvariantCulture, out var start) && start >= 0 =>
                    options with { Start = start },
                "--out" => options with { OutDirectory = value },
                "--filter" when FilterFactory.TryParse(value, out var filter) && filter != AlgorithmId.Raw =>
                    options with { Filter = filter },
                "--profile" when MockTraceGenerator.TryParseProfile(value, out var profile) => options with { Profile = profile },
                "--export-only" when bool.TryParse(value, out var exportOnly) => options with { ExportOnly = exportOnly },
                "--epsilon-cpu" when TryEpsilon(value, out var e) => options with { Epsilons = options.Epsilons with { Cpu = e } },
                "--epsilon-mem" when TryEpsilon(value, out var e) => options with { Epsilons = options.Epsilons with { Mem = e } },
                "--epsilon-disk" when TryEpsilon(value, out var e) => options with { Epsilons = options.Epsilons with { Disk = e } },
                "--epsilon-net" when TryEpsilon(value, out var e) => options with { Epsilons = options.Epsilons with { Net = e } },
                _ => null,
            };

            if (updated is null)
            {
                return false;
            }

            options = updated;
        }

        return options.Flush <= RawBatchAssembler.MaxPointsPerSeries;
    }

    private static bool TryPositive(string text, out int value) =>
        int.TryParse(text, CultureInfo.InvariantCulture, out value) && value > 0;

    private static bool TryEpsilon(string text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value) && value >= 0;

    private sealed record Options(
        string Server,
        string? Name,
        int Duration,
        int Flush,
        int Seed,
        long Start,
        string OutDirectory,
        AlgorithmId Filter,
        MockEpsilons Epsilons,
        MockProfile Profile,
        bool ExportOnly);
}

/// <summary>Error bound per metric, in the unit of the metric: percent for CPU, memory, and disk,
/// bytes per second for network.</summary>
public sealed record MockEpsilons(float Cpu, float Mem, float Disk, float Net)
{
    public static readonly MockEpsilons Default = new(0.5f, 0.1f, 0.05f, 1000f);

    public float For(MetricKind kind) => kind switch
    {
        MetricKind.CpuUsage => Cpu,
        MetricKind.MemUsed => Mem,
        MetricKind.DiskUsed => Disk,
        _ => Net,
    };
}
