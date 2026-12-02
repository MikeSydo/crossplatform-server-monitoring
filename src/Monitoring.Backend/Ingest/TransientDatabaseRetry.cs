using Npgsql;

namespace Monitoring.Backend.Ingest;

/// <summary>
/// Runs a database transaction again when PostgreSQL aborted it for a reason that a retry resolves:
/// a deadlock (40P01) or a serialization failure (40001). Any other error is passed on unchanged.
/// </summary>
public static class TransientDatabaseRetry
{
    public const int MaxAttempts = 4;

    /// <summary>A short, growing, jittered pause, so two colliding transactions do not collide again.</summary>
    public static TimeSpan DefaultDelay(int attempt) =>
        TimeSpan.FromMilliseconds(25 * attempt * attempt + Random.Shared.Next(0, 25));

    public static bool IsTransient(Exception exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.SerializationFailure };

    public static async Task<T> RunAsync<T>(
        Func<CancellationToken, Task<T>> transaction, Func<int, TimeSpan> delay, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await transaction(cancellationToken);
            }
            catch (Exception exception) when (attempt < MaxAttempts && IsTransient(exception))
            {
                await Task.Delay(delay(attempt), cancellationToken);
            }
        }
    }
}
