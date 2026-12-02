using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Monitoring.Agent.Pipeline;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Agent.Mock;

/// <summary>
/// <c>replay</c>: runs one trace CSV through every requested filter, epsilon, and flush interval with
/// <see cref="TraceReplay"/> and writes one CSV row per configuration and metric. No backend is needed,
/// so a month of 1 Hz data is covered in minutes (decision A39). The analysis scripts compute
/// X and Y from these counters.
/// </summary>
public static class ReplayCommand
{
    private const string Usage = """
        Usage: replay --trace FILE [--out FILE] [--filters raw,gorilla,swing,deadband] [--flush 10,20,30]
                      [--epsilon-percents 0.1,0.5,1,2,5] [--epsilon-cpu E] [--epsilon-mem E] [--epsilon-disk E]
                      [--epsilon-net E] [--start UNIX_SECONDS]
        The trace is a metric,timestamp,value CSV (.csv or .csv.gz) from mock-feed or the agent trace recorder.
        Epsilon percents are a share of the value range of each series in the trace, rounded to float32; the
        network bound takes the smaller range of net.rx and net.tx. Epsilons in metric units (--epsilon-cpu and
        the others) add one more configuration; given alone they replace the percent grid. Windows start at the
        first sample unless --start is given. Defaults: --out analytics/results/traffic/<trace name>-replay.csv.
        """;

    private const string Header =
        "trace,filter,flush_seconds,epsilon_percent,metric,epsilon,raw_points,knots,anchors,sections,stream_bytes,"
        + "batches,body_bytes,json_bytes,error_max,error_sum,error_sum_squares,compared,missing,extra,filled,"
        + "value_min,value_max,first_ts,last_ts";

    public static async Task<int> RunAsync(string[] args, CancellationToken cancellationToken = default)
    {
        if (!TryParse(args, out var options))
        {
            await Console.Error.WriteLineAsync(Usage);
            return 2;
        }

        var traces = TraceReader.Read(options.Trace);
        var configs = Configurations(options, traces);
        var results = new ConcurrentBag<ReplayResult>();
        Parallel.ForEach(
            configs,
            new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Environment.ProcessorCount },
            config => results.Add(TraceReplay.Run(config, traces, options.Start)));

        var traceName = TraceName(options.Trace);
        var output = options.Out ?? Path.Combine("analytics", "results", "traffic", $"{traceName}-replay.csv");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        await File.WriteAllTextAsync(output, Format(traceName, traces, results), cancellationToken);
        Console.WriteLine($"Replayed {configs.Count} configurations over {traces.Sum(t => t.Points.Length)} points to {output}");
        return 0;
    }

    /// <summary>Every requested configuration. Raw and gorilla have no epsilon, so they appear once per flush interval.</summary>
    public static IReadOnlyList<ReplayConfig> Configurations(
        IReadOnlyList<AlgorithmId> filters,
        IReadOnlyList<int> flushes,
        IReadOnlyList<double> percents,
        MockEpsilons? absolute,
        IReadOnlyList<(MetricKind Kind, MetricPoint[] Points)> traces)
    {
        var configs = new List<ReplayConfig>();
        foreach (var flush in flushes)
        {
            foreach (var filter in filters)
            {
                if (filter is AlgorithmId.Raw or AlgorithmId.Gorilla)
                {
                    configs.Add(new ReplayConfig(filter, flush, null, new MockEpsilons(0, 0, 0, 0)));
                    continue;
                }

                configs.AddRange(percents.Select(p => new ReplayConfig(filter, flush, p, EpsilonsFor(p, traces))));
                if (absolute is not null)
                {
                    configs.Add(new ReplayConfig(filter, flush, null, absolute));
                }
            }
        }

        return configs;
    }

    /// <summary>Same rule as <c>analytics/run_sweep.py</c>: percent / 100 times the range, then rounded to float32.</summary>
    public static MockEpsilons EpsilonsFor(double percent, IReadOnlyList<(MetricKind Kind, MetricPoint[] Points)> traces)
    {
        double Range(MetricKind kind)
        {
            var points = traces.FirstOrDefault(t => t.Kind == kind).Points;
            return points is { Length: > 0 } ? points.Max(p => p.Value) - points.Min(p => p.Value) : 0;
        }

        var net = Math.Min(Range(MetricKind.NetRx), Range(MetricKind.NetTx));
        return new MockEpsilons(
            (float)(percent / 100 * Range(MetricKind.CpuUsage)),
            (float)(percent / 100 * Range(MetricKind.MemUsed)),
            (float)(percent / 100 * Range(MetricKind.DiskUsed)),
            (float)(percent / 100 * net));
    }

    /// <summary>
    /// Baseline level 1: the series as a JSON array of {"t":...,"v":...} objects, measured like
    /// <c>analytics/metrics.py</c> (whole numbers without a fraction, other values in shortest round-trip form).
    /// </summary>
    public static long JsonBytes(ReadOnlySpan<MetricPoint> points)
    {
        long bytes = 2 + Math.Max(points.Length - 1, 0);
        foreach (var point in points)
        {
            var value = point.Value == Math.Floor(point.Value) && Math.Abs(point.Value) < 1e15
                ? ((long)point.Value).ToString(CultureInfo.InvariantCulture)
                : point.Value.ToString("R", CultureInfo.InvariantCulture);
            bytes += "{\"t\":".Length + point.Timestamp.ToString(CultureInfo.InvariantCulture).Length
                + ",\"v\":".Length + value.Length + "}".Length;
        }

        return bytes;
    }

    private static IReadOnlyList<ReplayConfig> Configurations(Options options, IReadOnlyList<(MetricKind Kind, MetricPoint[] Points)> traces)
    {
        var percents = options.Percents ?? (options.Absolute is null ? [0.1, 0.5, 1, 2, 5] : []);
        return Configurations(options.Filters, options.Flushes, percents, options.Absolute, traces);
    }

    private static string Format(string traceName, IReadOnlyList<(MetricKind Kind, MetricPoint[] Points)> traces, IEnumerable<ReplayResult> results)
    {
        var json = traces.ToDictionary(t => t.Kind, t => JsonBytes(t.Points));
        var points = traces.ToDictionary(t => t.Kind, t => t.Points);
        var text = new StringBuilder(Header).Append('\n');
        var ordered = results
            .OrderBy(r => r.Config.FlushSeconds)
            .ThenBy(r => r.Config.Algorithm)
            .ThenBy(r => r.Config.EpsilonPercent ?? double.MaxValue);
        foreach (var result in ordered)
        {
            foreach (var series in result.Series)
            {
                var trace = points[series.Kind];
                text.AppendJoin(',',
                [
                    traceName,
                    FilterName(result.Config.Algorithm),
                    Number(result.Config.FlushSeconds),
                    result.Config.EpsilonPercent is { } percent ? Number(percent) : "",
                    MetricCode(series.Kind),
                    Number(series.Epsilon),
                    Number(series.RawPoints),
                    Number(series.Knots),
                    Number(series.Anchors),
                    Number(series.Sections),
                    Number(series.StreamBytes),
                    Number(result.Batches),
                    Number(result.BodyBytes),
                    Number(json[series.Kind]),
                    Number(series.ErrorMax),
                    Number(series.ErrorSum),
                    Number(series.ErrorSumOfSquares),
                    Number(series.Compared),
                    Number(series.Missing),
                    Number(series.Extra),
                    Number(series.Filled),
                    trace.Length > 0 ? Number(trace.Min(p => p.Value)) : "",
                    trace.Length > 0 ? Number(trace.Max(p => p.Value)) : "",
                    trace.Length > 0 ? Number(trace[0].Timestamp) : "",
                    trace.Length > 0 ? Number(trace[^1].Timestamp) : "",
                ]).Append('\n');
            }
        }

        return text.ToString();
    }

    public static string FilterName(AlgorithmId algorithm) => algorithm.ToString().ToLowerInvariant();

    public static string MetricCode(MetricKind kind) => kind switch
    {
        MetricKind.CpuUsage => "cpu.usage",
        MetricKind.MemUsed => "mem.used",
        MetricKind.DiskUsed => "disk.used",
        MetricKind.NetRx => "net.rx",
        _ => "net.tx",
    };

    private static string TraceName(string path)
    {
        var name = Path.GetFileName(path);
        foreach (var extension in new[] { ".csv.gz", ".csv" })
        {
            if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                return name[..^extension.Length];
            }
        }

        return name;
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Number(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static bool TryParse(string[] args, out Options options)
    {
        options = new Options("", null, [AlgorithmId.Raw, AlgorithmId.Gorilla, AlgorithmId.Swing, AlgorithmId.Deadband], [10, 20, 30], null, null, null);
        if (args.Length % 2 != 0)
        {
            return false;
        }

        var absolute = new float?[4];
        for (var i = 0; i < args.Length; i += 2)
        {
            var value = args[i + 1];
            Options? updated = args[i] switch
            {
                "--trace" when File.Exists(value) => options with { Trace = value },
                "--out" when !string.IsNullOrWhiteSpace(value) => options with { Out = value },
                "--filters" when TryList<AlgorithmId>(value, TryFilter, out var filters) => options with { Filters = filters },
                "--flush" when TryList<int>(value, TryFlush, out var flushes) => options with { Flushes = flushes },
                "--epsilon-percents" when TryList<double>(value, TryPercent, out var percents) => options with { Percents = percents },
                "--start" when long.TryParse(value, CultureInfo.InvariantCulture, out var start) => options with { Start = start },
                "--epsilon-cpu" when TryEpsilon(value, out absolute[0]) => options,
                "--epsilon-mem" when TryEpsilon(value, out absolute[1]) => options,
                "--epsilon-disk" when TryEpsilon(value, out absolute[2]) => options,
                "--epsilon-net" when TryEpsilon(value, out absolute[3]) => options,
                _ => null,
            };

            if (updated is null)
            {
                return false;
            }

            options = updated;
        }

        if (absolute.Any(e => e is not null))
        {
            if (absolute.Any(e => e is null))
            {
                return false;
            }

            options = options with { Absolute = new MockEpsilons(absolute[0]!.Value, absolute[1]!.Value, absolute[2]!.Value, absolute[3]!.Value) };
        }

        return options.Trace.Length > 0;
    }

    private delegate bool ItemParser<T>(string text, out T value);

    private static bool TryList<T>(string text, ItemParser<T> parse, out IReadOnlyList<T> values)
    {
        var items = new List<T>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!parse(part, out var item))
            {
                values = [];
                return false;
            }

            items.Add(item);
        }

        values = items;
        return items.Count > 0;
    }

    private static bool TryFilter(string text, out AlgorithmId value) => FilterFactory.TryParse(text, out value);

    private static bool TryFlush(string text, out int value) =>
        int.TryParse(text, CultureInfo.InvariantCulture, out value) && value > 0 && value <= RawBatchAssembler.MaxPointsPerSeries;

    private static bool TryPercent(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value) && value > 0;

    private static bool TryEpsilon(string text, out float? value)
    {
        value = null;
        if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && float.IsFinite(parsed) && parsed >= 0)
        {
            value = parsed;
            return true;
        }

        return false;
    }

    private sealed record Options(
        string Trace,
        string? Out,
        IReadOnlyList<AlgorithmId> Filters,
        IReadOnlyList<int> Flushes,
        IReadOnlyList<double>? Percents,
        MockEpsilons? Absolute,
        long? Start);
}
