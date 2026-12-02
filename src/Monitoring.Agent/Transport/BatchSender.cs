using System.Net;
using System.Net.Http.Headers;
using Monitoring.Shared.Protocol;

namespace Monitoring.Agent.Transport;

/// <summary>How the caller must treat a response (TELEMETRY_PIPELINE.md section 7).</summary>
public enum SendOutcome
{
    /// <summary>2xx: delete the batch from the outbox.</summary>
    Accepted,

    /// <summary>400: dead-letter, never retried.</summary>
    Rejected,

    /// <summary>401 or 403: stop sending and wait for re-enrollment.</summary>
    Unauthorized,

    /// <summary>429, 5xx, or a transport failure: retry with backoff.</summary>
    Retry,
}

public readonly record struct SendResult(SendOutcome Outcome, HttpStatusCode? Status);

/// <summary>Posts one batch body with the agent token. The token is only ever placed in the Authorization header.</summary>
public sealed class BatchSender(HttpClient http, string token)
{
    public const string OptimizedPath = "/api/agent/batches";
    public const string RawPath = "/api/agent/batches/raw";

    /// <summary>The ingest route of a sealed body: raw-binary batches (algorithm 0) go to the baseline endpoint.</summary>
    public static string PathFor(ReadOnlySpan<byte> body) =>
        BatchHeader.TryRead(body, out var header) == EnvelopeError.None && header.Algorithm == AlgorithmId.Raw
            ? RawPath
            : OptimizedPath;

    /// <summary>Replaced after re-enrollment, so queued batches go out with the new token.</summary>
    public string Token { get; set; } = token;

    public async Task<SendResult> SendAsync(string path, byte[] body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        request.Content = new ByteArrayContent(body);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            return new SendResult(Classify(response.StatusCode), response.StatusCode);
        }
        catch (HttpRequestException)
        {
            return new SendResult(SendOutcome.Retry, null);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new SendResult(SendOutcome.Retry, null);
        }
    }

    private static SendOutcome Classify(HttpStatusCode status) => (int)status switch
    {
        >= 200 and < 300 => SendOutcome.Accepted,
        401 or 403 => SendOutcome.Unauthorized,
        429 or >= 500 => SendOutcome.Retry,
        _ => SendOutcome.Rejected,
    };
}
