using Microsoft.AspNetCore.Mvc;
using Monitoring.Backend.Hosts;
using Monitoring.Shared.Contracts;

namespace Monitoring.Backend.Endpoints;

public static class HostEndpoints
{
    private const int MaxDisplayNameLength = 200;

    /// <summary>
    /// TODO(user-auth): open host management for development (GOAL.md decision A9). Task 5.3 puts the group
    /// behind the cookie scheme and the AdminOnly policy. Mapped only in Development.
    /// </summary>
    public static IEndpointRouteBuilder MapDevelopmentHostEndpoints(this IEndpointRouteBuilder routes)
    {
        var hosts = routes.MapGroup("/api/hosts").AllowAnonymous();
        hosts.MapPost("", CreateAsync);
        hosts.MapPost("/{id:guid}/enrollment-codes", IssueCodeAsync);
        hosts.MapPost("/{id:guid}/revoke", RevokeAsync);
        hosts.MapPost("/{id:guid}/archive", ArchiveAsync);
        hosts.MapPost("/{id:guid}/unarchive", UnarchiveAsync);
        hosts.MapDelete("/{id:guid}", DeleteAsync);
        return routes;
    }

    /// <summary>
    /// TODO(user-auth): open read endpoints for development (GOAL.md decision A35). Task 5.3 puts them
    /// behind the cookie scheme and the ViewerOrAdmin policy. Mapped only in Development.
    /// </summary>
    public static IEndpointRouteBuilder MapDevelopmentHostReadEndpoints(this IEndpointRouteBuilder routes)
    {
        var hosts = routes.MapGroup("/api/hosts").AllowAnonymous();
        hosts.MapGet("", async (bool? archived, HostQueryService query, CancellationToken ct) =>
            Results.Ok(await query.ListAsync(archived == true, ct)));
        hosts.MapGet("/{id:guid}", async (Guid id, bool? includeArchived, HostQueryService query, CancellationToken ct) =>
            await query.GetAsync(id, includeArchived == true, ct) is { } host ? Results.Ok(host) : HostNotFound());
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

    private static async Task<IResult> ArchiveAsync(Guid id, HostService hosts, CancellationToken cancellationToken) =>
        await hosts.ArchiveAsync(id, cancellationToken) ? Results.NoContent() : HostNotFound();

    private static async Task<IResult> UnarchiveAsync(Guid id, HostService hosts, CancellationToken cancellationToken) =>
        await hosts.UnarchiveAsync(id, cancellationToken) ? Results.NoContent() : HostNotFound();

    private static async Task<IResult> DeleteAsync(
        Guid id, [FromBody] DeleteHostRequest? request, HostService hosts, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request?.ConfirmationName))
        {
            return ApiProblem.Create(
                StatusCodes.Status400BadRequest, "invalid_request", "The host name confirmation is required.");
        }

        var result = await hosts.DeleteAsync(id, request.ConfirmationName, cancellationToken);
        return result switch
        {
            DeleteHostResult.Success => Results.NoContent(),
            DeleteHostResult.NotFound => HostNotFound(),
            DeleteHostResult.ConfirmationMismatch => ApiProblem.Create(
                StatusCodes.Status409Conflict, "host_confirmation_mismatch", "The confirmation name does not match the host name."),
            _ => Results.StatusCode(StatusCodes.Status500InternalServerError)
        };
    }

    private static IResult HostNotFound() =>
        ApiProblem.Create(StatusCodes.Status404NotFound, "host_not_found", "The host does not exist or is archived.");
}
