using System.Net;
using System.Net.Http.Headers;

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

public sealed class BatchSender(HttpClient http)
{
    public async Task<SendResult> SendAsync(string path, byte[] body, CancellationToken cancellationToken)
    {
        using var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

        try
        {
            using var response = await http.PostAsync(path, content, cancellationToken);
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
