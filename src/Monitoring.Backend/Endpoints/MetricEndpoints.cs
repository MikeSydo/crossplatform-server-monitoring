using Monitoring.Backend.Metrics;

namespace Monitoring.Backend.Endpoints;

public static class MetricEndpoints
{
    /// <summary>
    /// TODO(user-auth): open read endpoints for development (GOAL.md decision A35). Task 5.3 puts the group
    /// behind the cookie scheme and the ViewerOrAdmin policy. Mapped only in Development.
    /// </summary>
    public static IEndpointRouteBuilder MapDevelopmentMetricEndpoints(this IEndpointRouteBuilder routes)
    {
        var metrics = routes.MapGroup("/api/hosts/{id:guid}/metrics").AllowAnonymous();
        metrics.MapGet("/latest", LatestAsync);
        metrics.MapGet("/{kind}", SeriesAsync);
        return routes;
    }

    private static async Task<IResult> LatestAsync(Guid id, MetricQueryService metrics, CancellationToken ct) =>
        await metrics.GetLatestAsync(id, ct) is { } latest ? Results.Ok(latest) : HostNotFound();

    private static async Task<IResult> SeriesAsync(
        Guid id,
        string kind,
        MetricQueryService metrics,
        TimeProvider clock,
        CancellationToken ct,
        string? instance = null,
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        int? maxPoints = null)
    {
        if (!MetricQueryService.IsKnownKind(kind))
        {
            return Invalid($"Unknown metric kind '{kind}'.");
        }

        var points = maxPoints ?? MetricQueryService.DefaultMaxPoints;
        if (points is < 1 or > MetricQueryService.MaxMaxPoints)
        {
            return Invalid($"maxPoints must be between 1 and {MetricQueryService.MaxMaxPoints}.");
        }

        var end = to ?? clock.GetUtcNow();
        var start = from ?? end - TimeSpan.FromHours(1);
        if (start >= end)
        {
            return Invalid("from must be earlier than to.");
        }

        if (end - start > MetricQueryService.MaxRange)
        {
            return Invalid("The requested period must not exceed 31 days.");
        }

        var series = await metrics.GetSeriesAsync(id, kind, instance ?? "", start, end, points, ct);
        return series is null
            ? ApiProblem.Create(StatusCodes.Status404NotFound, "series_not_found", "The host or the metric series does not exist.")
            : Results.Ok(series);
    }

    private static IResult Invalid(string message) =>
        ApiProblem.Create(StatusCodes.Status400BadRequest, "invalid_request", message);

    private static IResult HostNotFound() =>
        ApiProblem.Create(StatusCodes.Status404NotFound, "host_not_found", "The host does not exist or is archived.");
}
