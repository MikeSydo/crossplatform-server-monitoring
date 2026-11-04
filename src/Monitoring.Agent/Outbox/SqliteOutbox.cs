using Microsoft.Data.Sqlite;
using Monitoring.Shared.Protocol;

namespace Monitoring.Agent.Outbox;

/// <summary>
/// Durable outbox in a SQLite file in the agent state directory, so queued batches survive a restart and
/// are replayed in order. Rejected batches move to a small dead_letter table for diagnosis.
/// </summary>
public sealed class SqliteOutbox : IOutbox
{
    private const int DeadLetterCapacity = 100;

    private readonly SqliteConnection _connection;
    private readonly int _capacity;
    private readonly Lock _lock = new();

    public SqliteOutbox(string path, int capacity)
    {
        _capacity = capacity;
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _connection.Open();
        Execute(
            """
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;
            CREATE TABLE IF NOT EXISTS outbox (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                batch_uid BLOB NOT NULL,
                created_at INTEGER NOT NULL,
                body BLOB NOT NULL,
                attempts INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS dead_letter (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                batch_uid BLOB NOT NULL,
                created_at INTEGER NOT NULL,
                failed_at INTEGER NOT NULL,
                body BLOB NOT NULL);
            """);
    }

    public int Count
    {
        get
        {
            lock (_lock)
            {
                using var command = Command("SELECT count(*) FROM outbox");
                return Convert.ToInt32(command.ExecuteScalar());
            }
        }
    }

    public int Enqueue(byte[] body)
    {
        lock (_lock)
        {
            using var transaction = _connection.BeginTransaction();
            using (var insert = Command("INSERT INTO outbox (batch_uid, created_at, body) VALUES ($uid, $now, $body)"))
            {
                insert.Parameters.AddWithValue("$uid", BatchUid(body));
                insert.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                insert.Parameters.AddWithValue("$body", body);
                insert.ExecuteNonQuery();
            }

            int dropped;
            using (var trim = Command(
                "DELETE FROM outbox WHERE id IN (SELECT id FROM outbox ORDER BY id DESC LIMIT -1 OFFSET $capacity)"))
            {
                trim.Parameters.AddWithValue("$capacity", _capacity);
                dropped = trim.ExecuteNonQuery();
            }

            transaction.Commit();
            return dropped;
        }
    }

    public bool TryPeekOldest(out OutboxEntry entry)
    {
        lock (_lock)
        {
            using var command = Command("SELECT id, body, attempts FROM outbox ORDER BY id LIMIT 1");
            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                entry = null!;
                return false;
            }

            entry = new OutboxEntry(reader.GetInt64(0), (byte[])reader[1], reader.GetInt32(2));
            return true;
        }
    }

    public void Remove(long id)
    {
        lock (_lock)
        {
            using var command = Command("DELETE FROM outbox WHERE id = $id");
            command.Parameters.AddWithValue("$id", id);
            command.ExecuteNonQuery();
        }
    }

    public void DeadLetter(long id)
    {
        lock (_lock)
        {
            using var transaction = _connection.BeginTransaction();
            using (var move = Command(
                """
                INSERT INTO dead_letter (batch_uid, created_at, failed_at, body)
                SELECT batch_uid, created_at, $now, body FROM outbox WHERE id = $id;
                DELETE FROM outbox WHERE id = $id;
                DELETE FROM dead_letter WHERE id IN (SELECT id FROM dead_letter ORDER BY id DESC LIMIT -1 OFFSET $keep);
                """))
            {
                move.Parameters.AddWithValue("$id", id);
                move.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                move.Parameters.AddWithValue("$keep", DeadLetterCapacity);
                move.ExecuteNonQuery();
            }

            transaction.Commit();
        }
    }

    public void RecordAttempt(long id)
    {
        lock (_lock)
        {
            using var command = Command("UPDATE outbox SET attempts = attempts + 1 WHERE id = $id");
            command.Parameters.AddWithValue("$id", id);
            command.ExecuteNonQuery();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _connection.Dispose();
        }
    }

    private static byte[] BatchUid(byte[] body) =>
        BatchHeader.TryRead(body, out var header) == EnvelopeError.None ? header.BatchId.ToByteArray(bigEndian: true) : [];

    private SqliteCommand Command(string sql)
    {
        var command = _connection.CreateCommand();
        command.CommandText = sql;
        return command;
    }

    private void Execute(string sql)
    {
        using var command = Command(sql);
        command.ExecuteNonQuery();
    }
}
