using Monitoring.Backend.Hosts;
using Monitoring.Shared.Contracts;

namespace Monitoring.Backend.Endpoints;

public static class HostEndpoints
{
    private const int MaxDisplayNameLength = 200;

    /// <summary>
    /// TODO(phase 5): open host management for development (GOAL.md decision A9). Task 5.3 puts the group
    /// behind the cookie scheme and the AdminOnly policy. Mapped only in Development.
    /// </summary>
    public static IEndpointRouteBuilder MapDevelopmentHostEndpoints(this IEndpointRouteBuilder routes)
    {
        var hosts = routes.MapGroup("/api/hosts").AllowAnonymous();
        hosts.MapPost("", CreateAsync);
        hosts.MapPost("/{id:guid}/enrollment-codes", IssueCodeAsync);
        hosts.MapPost("/{id:guid}/revoke", RevokeAsync);
        return routes;
    }

    private static async Task<IResult> CreateAsync(
        CreateHostRequest? request, HostService hosts, HttpContext context, CancellationToken cancellationToken)
    {
        var name = request?.DisplayName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > MaxDisplayNameLength)
        {
            return ApiProblem.Create(
                StatusCodes.Status400BadRequest, "invalid_request", $"A display name of 1 to {MaxDisplayNameLength} characters is required.");
        }

        var created = await hosts.CreateAsync(name, cancellationToken);
        context.Response.Headers.CacheControl = "no-store";
        return Results.Created($"/api/hosts/{created.HostId}", created);
    }

    private static async Task<IResult> IssueCodeAsync(Guid id, HostService hosts, HttpContext context, CancellationToken cancellationToken)
    {
        var code = await hosts.IssueCodeAsync(id, cancellationToken);
        if (code is null)
        {
            return HostNotFound();
        }

        context.Response.Headers.CacheControl = "no-store";
        return Results.Created((string?)null, code);
    }

    private static async Task<IResult> RevokeAsync(Guid id, HostService hosts, CancellationToken cancellationToken) =>
        await hosts.RevokeAsync(id, cancellationToken) ? Results.NoContent() : HostNotFound();

    private static IResult HostNotFound() =>
        ApiProblem.Create(StatusCodes.Status404NotFound, "host_not_found", "The host does not exist or is archived.");
}
