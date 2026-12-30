namespace Infrastructure.Live;

internal abstract class QueuedWrite<TResult>(CancellationToken token, long? revision = null)
{
    public CancellationToken Token => token;
    public long? Revision => revision;
    public TaskCompletionSource<TResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

// Queue writers before renting a pooled connection. PostgreSQL still owns the row lock.
public sealed class LiveSignal : Play.DeadlineSignal
{
    internal const int MaxQueues = 256;
    internal const int MaxBatchSize = 32;
    private readonly Dictionary<Guid, WriterQueue> writers = [];
    private readonly WriterQueue overflow = new();
    // Only the room writer mutates its inner dictionary. The deadline worker enumerates room IDs.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, Dictionary<string, DateTime>> lost = new();

    internal void DeferDisconnect(Guid room, string connection, DateTime at)
    {
        lost.GetOrAdd(room, static _ => new()).TryAdd(connection, at);
        Wake();
    }

    internal IEnumerable<Guid> PendingRooms => lost.IsEmpty ? [] : lost.Keys;
    internal bool Pending(Guid room) => lost.ContainsKey(room);
    internal Dictionary<string, DateTime>? Disconnections(Guid room) => lost.GetValueOrDefault(room);
    internal void Recovered(Guid room) => lost.TryRemove(room, out _);

    private sealed class WriterQueue
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public object? Tail;
        public int Users;
    }

    // Called under writers. Queue the wait before releasing the lock so a host command
    // always separates the answers that arrived before and after it.
    private WriterQueue QueueFor(Guid id)
    {
        if (writers.TryGetValue(id, out var current)) return current;
        if (writers.Count >= MaxQueues || overflow.Users > 0) return overflow;
        return writers[id] = new WriterQueue();
    }

    internal async Task<IDisposable> EnterAsync(Guid id, CancellationToken token)
    {
        WriterQueue queue;
        Task wait;
        lock (writers)
        {
            queue = QueueFor(id);
            queue.Tail = null;
            queue.Users++;
            wait = queue.Gate.WaitAsync(token);
        }
        try
        {
            await wait;
            return new Lease(this, id, queue);
        }
        catch
        {
            Release(id, queue);
            throw;
        }
    }

    internal Task<object> AnswerAsync(QueuedAnswer item)
        => BatchAsync<QueuedAnswer, object>(item.Command.Id, item, item.Game.ExecuteAnswersAsync);

    // Only consecutive writes of the same type may share a transaction. An intervening
    // command, join or change of transport always ends an answer group.
    internal async Task<TResult> BatchAsync<T, TResult>(Guid id, T item, Func<List<T>, Task> execute)
        where T : QueuedWrite<TResult>
    {
        item.Token.ThrowIfCancellationRequested();
        WriterQueue queue;
        List<T> batch;
        Task? wait = null;
        lock (writers)
        {
            queue = QueueFor(id);
            if (queue.Tail is List<T> { Count: < MaxBatchSize } tail && tail[0].Revision == item.Revision)
            {
                batch = tail;
                batch.Add(item);
            }
            else
            {
                queue.Users++;
                wait = queue.Gate.WaitAsync();
                batch = [item];
                // Never delay a lone request or combine different rooms on the overflow gate.
                queue.Tail = queue != overflow && !wait.IsCompleted ? batch : null;
            }
        }
        if (wait != null)
        {
            await wait;
            using var lease = new Lease(this, id, queue);
            lock (writers)
                if (queue.Tail == batch) queue.Tail = null;
            try
            {
                foreach (var entry in batch)
                    if (entry.Token.IsCancellationRequested) entry.Completion.SetCanceled(entry.Token);
                batch.RemoveAll(entry => entry.Completion.Task.IsCanceled);
                if (batch.Count > 0) await execute(batch);
            }
            catch (Exception error)
            {
                foreach (var entry in batch) entry.Completion.TrySetException(error);
            }
        }
        return await item.Completion.Task;
    }

    private void Release(Guid id, WriterQueue queue)
    {
        lock (writers)
        {
            if (--queue.Users == 0 && queue != overflow) writers.Remove(id);
        }
    }

    private sealed class Lease(LiveSignal signal, Guid id, WriterQueue queue) : IDisposable
    {
        public void Dispose()
        {
            queue.Gate.Release();
            signal.Release(id, queue);
        }
    }
}
