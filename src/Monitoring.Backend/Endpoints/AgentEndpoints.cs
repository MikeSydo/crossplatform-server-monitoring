using Monitoring.Backend.Ingest;

namespace Monitoring.Backend.Endpoints;

public static class AgentEndpoints
{
    private const int MaxBodyBytes = 1024 * 1024;
    private const string OctetStream = "application/octet-stream";

    public static IEndpointRouteBuilder MapAgentEndpoints(this IEndpointRouteBuilder routes)
    {
        // TODO(phase 2): the group is open. Task 2.7 adds the AgentToken scheme, the agent policy,
        // and the check that the envelope host ID equals the host_id claim.
        var group = routes.MapGroup("/api/agent");
        group.MapPost("/batches/raw", IngestRawAsync);
        return routes;
    }

    private static async Task<IResult> IngestRawAsync(HttpContext context, IngestService ingest, CancellationToken cancellationToken)
    {
        if (!string.Equals(context.Request.ContentType, OctetStream, StringComparison.OrdinalIgnoreCase))
        {
            return Problem(StatusCodes.Status415UnsupportedMediaType, "unsupported_media_type", $"Content-Type must be {OctetStream}.");
        }

        var body = await ReadBodyAsync(context.Request, cancellationToken);
        if (body is null)
        {
            return Problem(StatusCodes.Status413PayloadTooLarge, "payload_too_large", $"The body exceeds {MaxBodyBytes} bytes.");
        }

        if (!BatchValidator.TryValidateRaw(body, out var batch, out var failure))
        {
            return Problem(StatusCodes.Status400BadRequest, failure.Code, failure.Detail);
        }

        var result = await ingest.IngestAsync(batch!, cancellationToken);
        return result.Outcome switch
        {
            IngestOutcome.Created => Results.Accepted(),
            IngestOutcome.Duplicate => Results.Ok(),
            IngestOutcome.UnknownHost => Problem(StatusCodes.Status400BadRequest, "unknown_host", "The host ID is not known."),
            _ => Problem(StatusCodes.Status400BadRequest, result.Failure!.Value.Code, result.Failure.Value.Detail),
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

    private static IResult Problem(int status, string code, string detail) =>
        Results.Problem(
            statusCode: status,
            title: code,
            detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}
