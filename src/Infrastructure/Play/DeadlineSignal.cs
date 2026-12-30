namespace Infrastructure.Play;

// Wake the local worker when a request creates an earlier deadline. PostgreSQL remains authoritative.
public class DeadlineSignal : IDisposable
{
    private readonly SemaphoreSlim changed = new(0, 1);

    public void Wake()
    {
        lock (changed)
        {
            if (changed.CurrentCount == 0) changed.Release();
        }
    }

    public Task WaitAsync(TimeSpan delay, CancellationToken token) => changed.WaitAsync(delay, token);
    public void Dispose() => changed.Dispose();
}
