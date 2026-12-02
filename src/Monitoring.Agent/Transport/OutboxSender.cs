using Monitoring.Agent.Outbox;

namespace Monitoring.Agent.Transport;

/// <summary>
/// Stage S6: sends the oldest batch of the outbox, one request at a time, and acts on the response
/// (TELEMETRY_PIPELINE.md section 7): 2xx removes it, 400 dead-letters it, 429, 5xx, and timeouts retry
/// with backoff, and 401 or 403 stops sending until a new credential appears after re-enrollment.
/// </summary>
public sealed class OutboxSender(
    IOutbox outbox,
    BatchSender sender,
    BackoffPolicy backoff,
    Func<string?> loadToken,
    TimeSpan credentialPollInterval,
    TimeProvider clock,
    ILogger logger)
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    /// <summary>Wakes the loop after a batch was enqueued.</summary>
    public void Notify()
    {
        try
        {
            _signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already signaled.
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            if (!outbox.TryPeekOldest(out var entry))
            {
                await _signal.WaitAsync(cancellationToken);
                continue;
            }

            var result = await sender.SendAsync(BatchSender.PathFor(entry.Body), entry.Body, cancellationToken);
            switch (result.Outcome)
            {
                case SendOutcome.Accepted:
                    outbox.Remove(entry.Id);
                    backoff.Reset();
                    break;

                case SendOutcome.Rejected:
                    outbox.DeadLetter(entry.Id);
                    backoff.Reset();
                    logger.LogWarning("A batch was rejected with HTTP {Status} and moved to the dead letters.", (int?)result.Status);
                    break;

                case SendOutcome.Retry:
                    outbox.RecordAttempt(entry.Id);
                    var delay = backoff.NextDelay();
                    logger.LogInformation("Sending failed (HTTP {Status}), retrying in {Delay:F1} s.", (int?)result.Status, delay.TotalSeconds);
                    await Task.Delay(delay, clock, cancellationToken);
                    break;

                case SendOutcome.Unauthorized:
                    logger.LogError(
                        "The backend rejected the agent token (HTTP {Status}). Sending is paused and the outbox is kept until the agent is enrolled again.",
                        (int?)result.Status);
                    await WaitForNewCredentialAsync(cancellationToken);
                    break;
            }
        }
    }

    private async Task WaitForNewCredentialAsync(CancellationToken cancellationToken)
    {
        var rejected = sender.Token;
        while (true)
        {
            await Task.Delay(credentialPollInterval, clock, cancellationToken);
            if (loadToken() is { } token && token != rejected)
            {
                sender.Token = token;
                backoff.Reset();
                logger.LogInformation("A new agent credential was found. Sending resumes.");
                return;
            }
        }
    }
}
