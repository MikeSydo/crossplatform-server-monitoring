using Monitoring.Backend.Auth;
using Monitoring.Backend.Enrollment;
using Monitoring.Backend.Ingest;
using Monitoring.Shared.Contracts;

namespace Monitoring.Backend.Endpoints;

public static class AgentEndpoints
{
    public const string EnrollRateLimit = "enroll";

    private const int MaxBodyBytes = 1024 * 1024;
    private const int MaxCodeLength = 64;
    private const string OctetStream = "application/octet-stream";

    public static IEndpointRouteBuilder MapAgentEndpoints(this IEndpointRouteBuilder routes)
    {
        // Anonymous by design: the one-time code is the credential (ARCHITECTURE.md section 3).
        routes.MapPost("/api/agent/enroll", EnrollAsync)
            .AllowAnonymous()
            .RequireRateLimiting(EnrollRateLimit);

        var batches = routes.MapGroup("/api/agent/batches").RequireAuthorization(AuthPolicies.AgentOnly);
        batches.MapPost("", (HttpContext context, IngestService ingest, CancellationToken cancellationToken) =>
            IngestAsync(context, ingest, raw: false, cancellationToken));
        batches.MapPost("/raw", (HttpContext context, IngestService ingest, CancellationToken cancellationToken) =>
            IngestAsync(context, ingest, raw: true, cancellationToken));
        return routes;
    }

    private static async Task<IResult> EnrollAsync(
        EnrollRequest? request, EnrollmentService enrollment, HttpContext context, CancellationToken cancellationToken)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Code) || request.Code.Length > MaxCodeLength)
        {
            return ApiProblem.Create(StatusCodes.Status400BadRequest, "invalid_request", "An enrollment code is required.");
        }

        var response = await enrollment.RedeemAsync(request, cancellationToken);
        if (response is null)
        {
            return ApiProblem.Create(
                StatusCodes.Status400BadRequest, "enrollment_code_invalid", "The enrollment code is unknown, used, or expired.");
        }

        // The token is shown once and must not stay in any cache on the way.
        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(response);
    }

    // The optimized and the baseline endpoint differ only in the algorithms they accept and in the stream decoding.
    private static async Task<IResult> IngestAsync(HttpContext context, IngestService ingest, bool raw, CancellationToken cancellationToken)
    {
        if (!string.Equals(context.Request.ContentType, OctetStream, StringComparison.OrdinalIgnoreCase))
        {
            return ApiProblem.Create(StatusCodes.Status415UnsupportedMediaType, "unsupported_media_type", $"Content-Type must be {OctetStream}.");
        }

        var body = await ReadBodyAsync(context.Request, cancellationToken);
        if (body is null)
        {
            return ApiProblem.Create(StatusCodes.Status413PayloadTooLarge, "payload_too_large", $"The body exceeds {MaxBodyBytes} bytes.");
        }

        if (raw
                ? !BatchValidator.TryValidateRaw(body, out var batch, out var failure)
                : !BatchValidator.TryValidateOptimized(body, out batch, out failure))
        {
            return ApiProblem.Create(StatusCodes.Status400BadRequest, failure.Code, failure.Detail);
        }

        // An agent may only write its own host (ARCHITECTURE.md section 4.3).
        if (AgentClaims.GetHostId(context.User) != batch!.Header.HostId)
        {
            return ApiProblem.Create(StatusCodes.Status403Forbidden, "host_mismatch", "The batch host ID does not match the agent token.");
        }

        var result = await ingest.IngestAsync(batch, cancellationToken);
        return result.Outcome switch
        {
            IngestOutcome.Created => Results.Accepted(),
            IngestOutcome.Duplicate => Results.Ok(),
            IngestOutcome.UnknownHost => ApiProblem.Create(StatusCodes.Status400BadRequest, "unknown_host", "The host ID is not known."),
            _ => ApiProblem.Create(StatusCodes.Status400BadRequest, result.Failure!.Value.Code, result.Failure.Value.Detail),
        };
    }

    /// <summary>Reads the whole body, or returns null when it is larger than <see cref="MaxBodyBytes"/>.</summary>
    private static async Task<byte[]?> ReadBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength > MaxBodyBytes)
        {
            return null;
        }

        using var buffer = new MemoryStream((int)Math.Min(request.ContentLength ?? 0, MaxBodyBytes));
        var chunk = new byte[8192];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxBodyBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
