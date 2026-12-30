using System.Collections.Concurrent;
using Application.Quizzes.Editor;

namespace Tests.Common;

public sealed class TestMediaStore : IMediaStore
{
    private readonly ConcurrentDictionary<string, byte[]> files = new();
    public bool FailDelete { get; set; }

    public Func<Task>? BeforeDelete { get; set; }
    public Func<Task>? AfterWrite { get; set; }
    public Func<Task>? BeforeRead { get; set; }
    private int reads;
    public int Reads => Volatile.Read(ref reads);
    public int Count => files.Count;

    public Task PutAsync(string key, byte[] bytes, CancellationToken token)
    {
        files[key] = bytes;
        return AfterWrite?.Invoke() ?? Task.CompletedTask;
    }

    public async Task<byte[]> ReadAsync(string key, CancellationToken token)
    {
        Interlocked.Increment(ref reads);
        if (BeforeRead != null) await BeforeRead().WaitAsync(token);
        return files[key];
    }

    public async Task DeleteAsync(string key, CancellationToken token)
    {
        if (BeforeDelete != null) await BeforeDelete().WaitAsync(token);
        if (FailDelete) throw new IOException("Storage offline");
        files.TryRemove(key, out _);
    }
}
