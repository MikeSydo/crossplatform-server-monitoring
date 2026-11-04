using Monitoring.Agent.Outbox;
using Monitoring.Agent.Pipeline;
using Monitoring.Shared.Protocol;

namespace Monitoring.Tests.Unit.Agent;

/// <summary>Both outbox implementations: FIFO order, capacity, dead letters, attempts, and SQLite replay (task 2.6).</summary>
public sealed class OutboxTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"outbox-{Guid.NewGuid():N}");

    public OutboxTests() => Directory.CreateDirectory(_directory);

    public static TheoryData<string> Kinds => ["memory", "sqlite"];

    private IOutbox Create(string kind, int capacity = 10) => kind == "memory"
        ? new InMemoryOutbox(capacity)
        : new SqliteOutbox(Path.Combine(_directory, "outbox.db"), capacity);

    private static byte[] Body(byte marker)
    {
        var body = BatchAssembler.SealEmpty(AlgorithmId.Swing, Guid.NewGuid(), Guid.CreateVersion7());
        body[^1] = marker;
        return body;
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Batches_LeaveInCreationOrder(string kind)
    {
        using var outbox = Create(kind);
        outbox.Enqueue(Body(1));
        outbox.Enqueue(Body(2));

        Assert.True(outbox.TryPeekOldest(out var first));
        Assert.Equal(1, first.Body[^1]);
        outbox.Remove(first.Id);
        Assert.True(outbox.TryPeekOldest(out var second));
        Assert.Equal(2, second.Body[^1]);
        outbox.Remove(second.Id);

        Assert.False(outbox.TryPeekOldest(out _));
        Assert.Equal(0, outbox.Count);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void FullOutbox_DropsTheOldest(string kind)
    {
        using var outbox = Create(kind, capacity: 2);
        Assert.Equal(0, outbox.Enqueue(Body(1)));
        Assert.Equal(0, outbox.Enqueue(Body(2)));

        Assert.Equal(1, outbox.Enqueue(Body(3)));

        Assert.Equal(2, outbox.Count);
        Assert.True(outbox.TryPeekOldest(out var oldest));
        Assert.Equal(2, oldest.Body[^1]);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void DeadLetter_RemovesTheBatch_AndAttemptsAreCounted(string kind)
    {
        using var outbox = Create(kind);
        outbox.Enqueue(Body(1));
        outbox.Enqueue(Body(2));
        Assert.True(outbox.TryPeekOldest(out var first));

        outbox.RecordAttempt(first.Id);
        outbox.RecordAttempt(first.Id);
        Assert.True(outbox.TryPeekOldest(out var retried));
        Assert.Equal(2, retried.Attempts);

        outbox.DeadLetter(first.Id);
        Assert.True(outbox.TryPeekOldest(out var next));
        Assert.Equal(2, next.Body[^1]);
        Assert.Equal(1, outbox.Count);
    }

    [Fact]
    public void SqliteOutbox_ReplaysQueuedBatchesAfterARestart_InOrder()
    {
        var path = Path.Combine(_directory, "outbox.db");
        using (var outbox = new SqliteOutbox(path, 10))
        {
            outbox.Enqueue(Body(1));
            outbox.Enqueue(Body(2));
            outbox.Enqueue(Body(3));
            Assert.True(outbox.TryPeekOldest(out var first));
            outbox.Remove(first.Id);
        }

        using var reopened = new SqliteOutbox(path, 10);
        Assert.Equal(2, reopened.Count);
        Assert.True(reopened.TryPeekOldest(out var oldest));
        Assert.Equal(2, oldest.Body[^1]);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
