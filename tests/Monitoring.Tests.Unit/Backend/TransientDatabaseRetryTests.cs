using Monitoring.Backend.Ingest;
using Npgsql;

namespace Monitoring.Tests.Unit.Backend;

/// <summary>An ingest transaction that PostgreSQL aborted with a deadlock is run again, other errors are not.</summary>
public class TransientDatabaseRetryTests
{
    private static PostgresException Error(string sqlState) => new("aborted", "ERROR", "ERROR", sqlState);

    private static TimeSpan NoDelay(int attempt) => TimeSpan.Zero;

    [Theory]
    [InlineData(PostgresErrorCodes.DeadlockDetected)]
    [InlineData(PostgresErrorCodes.SerializationFailure)]
    public async Task TransientError_RunsTheTransactionAgain(string sqlState)
    {
        var calls = 0;

        var result = await TransientDatabaseRetry.RunAsync(_ =>
        {
            calls++;
            return calls < 3 ? throw Error(sqlState) : Task.FromResult(42);
        }, NoDelay, default);

        Assert.Equal(42, result);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task PersistentDeadlock_GivesUpAfterTheLastAttempt()
    {
        var calls = 0;

        var error = await Assert.ThrowsAsync<PostgresException>(() => TransientDatabaseRetry.RunAsync<int>(_ =>
        {
            calls++;
            throw Error(PostgresErrorCodes.DeadlockDetected);
        }, NoDelay, default));

        Assert.Equal(PostgresErrorCodes.DeadlockDetected, error.SqlState);
        Assert.Equal(TransientDatabaseRetry.MaxAttempts, calls);
    }

    [Fact]
    public async Task OtherErrors_AreNotRetried()
    {
        var calls = 0;

        await Assert.ThrowsAsync<PostgresException>(() => TransientDatabaseRetry.RunAsync<int>(_ =>
        {
            calls++;
            throw Error(PostgresErrorCodes.UniqueViolation);
        }, NoDelay, default));

        Assert.Equal(1, calls);
    }

    [Fact]
    public void Delay_GrowsWithTheAttempt()
    {
        Assert.InRange(TransientDatabaseRetry.DefaultDelay(1).TotalMilliseconds, 25, 50);
        Assert.InRange(TransientDatabaseRetry.DefaultDelay(3).TotalMilliseconds, 225, 250);
    }
}
