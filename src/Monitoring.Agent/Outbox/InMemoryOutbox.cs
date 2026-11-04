namespace Monitoring.Agent.Outbox;

/// <summary>Outbox that lives only as long as the process. Dead-lettered batches are counted and dropped.</summary>
public sealed class InMemoryOutbox(int capacity) : IOutbox
{
    private readonly LinkedList<OutboxEntry> _entries = new();
    private readonly Lock _lock = new();
    private long _nextId = 1;

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    public long DeadLettered { get; private set; }

    public int Enqueue(byte[] body)
    {
        lock (_lock)
        {
            _entries.AddLast(new OutboxEntry(_nextId++, body, 0));
            var dropped = 0;
            while (_entries.Count > capacity)
            {
                _entries.RemoveFirst();
                dropped++;
            }

            return dropped;
        }
    }

    public bool TryPeekOldest(out OutboxEntry entry)
    {
        lock (_lock)
        {
            entry = _entries.First?.Value!;
            return _entries.Count > 0;
        }
    }

    public void Remove(long id)
    {
        lock (_lock)
        {
            RemoveEntry(id);
        }
    }

    public void DeadLetter(long id)
    {
        lock (_lock)
        {
            if (RemoveEntry(id))
            {
                DeadLettered++;
            }
        }
    }

    public void RecordAttempt(long id)
    {
        lock (_lock)
        {
            for (var node = _entries.First; node is not null; node = node.Next)
            {
                if (node.Value.Id == id)
                {
                    node.Value = node.Value with { Attempts = node.Value.Attempts + 1 };
                    return;
                }
            }
        }
    }

    public void Dispose()
    {
    }

    private bool RemoveEntry(long id)
    {
        for (var node = _entries.First; node is not null; node = node.Next)
        {
            if (node.Value.Id == id)
            {
                _entries.Remove(node);
                return true;
            }
        }

        return false;
    }
}
