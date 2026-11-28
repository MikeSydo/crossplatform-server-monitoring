namespace Monitoring.Shared.Contracts;

/// <summary>Last stored sample of one series, from <c>GET /api/hosts/{id}/metrics/latest</c>.</summary>
public sealed record LatestMetric(string Kind, string Unit, string Instance, DateTimeOffset Ts, double Value);

/// <summary>One chart point. A null value marks a gap in the data.</summary>
public sealed record MetricPointDto(DateTimeOffset Ts, double? Value);

/// <summary>Response of <c>GET /api/hosts/{id}/metrics/{kind}</c>.</summary>
public sealed record MetricSeriesResponse(
    string Kind, string Unit, string Instance, int BucketSeconds, IReadOnlyList<MetricPointDto> Points);
