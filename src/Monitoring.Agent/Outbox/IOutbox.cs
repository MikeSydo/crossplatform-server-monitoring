namespace Monitoring.Agent.Outbox;

/// <summary>A sealed batch waiting to be sent.</summary>
public sealed record OutboxEntry(long Id, byte[] Body, int Attempts);

/// <summary>
/// Stage S5: a bounded FIFO of sealed batch bodies (TELEMETRY_PIPELINE.md section 7). Batches leave in
/// creation order. When the outbox is full, the oldest batch is dropped. Thread-safe: the sampling loop
/// enqueues while the transport loop peeks and removes.
/// </summary>
public interface IOutbox : IDisposable
{
    int Count { get; }

    /// <summary>Appends a batch and returns how many of the oldest batches were dropped to stay within capacity.</summary>
    int Enqueue(byte[] body);

    bool TryPeekOldest(out OutboxEntry entry);

    /// <summary>The batch was accepted (2xx).</summary>
    void Remove(long id);

    /// <summary>The batch was rejected (400) and is never retried.</summary>
    void DeadLetter(long id);

    /// <summary>A send attempt failed with a retryable outcome.</summary>
    void RecordAttempt(long id);
}
