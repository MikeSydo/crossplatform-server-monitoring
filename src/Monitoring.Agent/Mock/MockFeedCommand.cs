using System.Globalization;
using Monitoring.Agent.Transport;
using Monitoring.Shared.Contracts;
using Monitoring.Shared.Metrics;

namespace Monitoring.Agent.Mock;

/// <summary>
/// <c>mock-feed</c>: generates a deterministic trace, exports it to CSV, and sends it to the raw ingest endpoint
/// in flush-sized batches. Time is simulated, so an hour of data is sent in seconds.
/// </summary>
public static class MockFeedCommand
{
    private const string RawPath = "/api/agent/batches/raw";
    private const long DefaultStart = 1_760_000_000;

    private const string Usage = """
        Usage: mock-feed [--server URL] [--host-id GUID] [--duration SECONDS] [--flush SECONDS]
                         [--seed N] [--start UNIX_SECONDS] [--out DIRECTORY]
        Defaults: --server http://localhost:5103, the dev raw host, 3600 s, 30 s, seed 42, start 1760000000, out research/traces.
        """;

    public static async Task<int> RunAsync(string[] args, CancellationToken cancellationToken = default)
    {
        if (!TryParse(args, out var options))
        {
            await Console.Error.WriteLineAsync(Usage);
            return 2;
        }

        var generator = new MockTraceGenerator(options.Seed);
        var traces = MockTraceGenerator.Kinds
            .Select(kind => (Kind: kind, Points: generator.Generate(kind, options.Start, options.Duration)))
            .ToArray();

        var file = Path.Combine(options.OutDirectory, $"mock-seed{options.Seed}-start{options.Start}-{options.Duration}s.csv");
        await TraceExporter.ExportAsync(file, traces, cancellationToken);
        Console.WriteLine($"Exported {traces.Sum(t => t.Points.Length)} points to {file}");

        using var http = new HttpClient();
        http.BaseAddress = new Uri(options.Server);
        var sender = new BatchSender(http);
        var result = await FeedAsync(sender, options.HostId, options.Start, options.Duration, options.Flush, traces, cancellationToken);
        if (result.Failure is { } failure)
        {
            await Console.Error.WriteLineAsync(failure);
            return 1;
        }

        Console.WriteLine($"Sent {result.Batches} batches, {result.Points} points, {result.BodyBytes} body bytes.");
        return 0;
    }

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
                return new FeedResult(batches, points, bodyBytes, $"Batch {batches + 1} failed: {result.Outcome} (HTTP {(int?)result.Status}).");
            }

            batches++;
            bodyBytes += body.Length;
            points += window.Sum(s => s.Item2.Length);
        }

        return new FeedResult(batches, points, bodyBytes, null);
    }

    public sealed record FeedResult(long Batches, long Points, long BodyBytes, string? Failure);

    private static bool TryParse(string[] args, out Options options)
    {
        options = new Options("http://localhost:5103", DevHosts.Raw, 3600, 30, 42, DefaultStart, Path.Combine("research", "traces"));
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
                "--host-id" when Guid.TryParse(value, out var host) => options with { HostId = host },
                "--duration" when TryPositive(value, out var duration) => options with { Duration = duration },
                "--flush" when TryPositive(value, out var flush) => options with { Flush = flush },
                "--seed" when int.TryParse(value, CultureInfo.InvariantCulture, out var seed) => options with { Seed = seed },
                "--start" when long.TryParse(value, CultureInfo.InvariantCulture, out var start) && start >= 0 =>
                    options with { Start = start },
                "--out" => options with { OutDirectory = value },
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

    private sealed record Options(string Server, Guid HostId, int Duration, int Flush, int Seed, long Start, string OutDirectory);
}
