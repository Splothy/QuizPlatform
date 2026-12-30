using Application.Quizzes.Editor;

namespace Infrastructure.Editor;

// Limit native bitmap allocations across users, including imports from the old file store.
public sealed class ImageProcessingQueue : IDisposable
{
    internal const int MaxWaiting = 4;
    private readonly SemaphoreSlim worker = new(1, 1);
    private int admitted;

    internal int Processing => 1 - worker.CurrentCount;
    internal int Waiting => Math.Max(0, Volatile.Read(ref admitted) - Processing);

    internal async Task<IDisposable> EnterAsync(CancellationToken token)
    {
        try
        {
            if (Interlocked.Increment(ref admitted) > MaxWaiting + 1)
                throw new EditorException(503, "Image processing is busy. Retry later.");
            await worker.WaitAsync(token);
            return new Lease(this);
        }
        catch
        {
            Interlocked.Decrement(ref admitted);
            throw;
        }
    }

    private sealed class Lease(ImageProcessingQueue owner) : IDisposable
    {
        public void Dispose()
        {
            Interlocked.Decrement(ref owner.admitted);
            owner.worker.Release();
        }
    }

    public void Dispose() => worker.Dispose();
}
