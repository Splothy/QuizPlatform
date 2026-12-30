using Microsoft.Extensions.Caching.Memory;

namespace Infrastructure.Administration;

// Bound custom date ranges independently of the framework caches. Only admins use this gate.
public sealed class AnalyticsCache : IDisposable
{
    private readonly IMemoryCache cache = new MemoryCache(new MemoryCacheOptions { SizeLimit = 48 });
    private readonly SemaphoreSlim gate = new(1, 1);
    private long version;

    public void Invalidate() => Interlocked.Increment(ref version);

    public async Task<T> GetAsync<T>(object key, int minutes, Func<Task<T>> load, CancellationToken token)
        where T : class
    {
        var entry = (Interlocked.Read(ref version), key);
        if (cache.TryGetValue<T>(entry, out var value)) return value!;
        await gate.WaitAsync(token);
        try
        {
            if (cache.TryGetValue<T>(entry, out value)) return value!;
            var result = await load();
            cache.Set(entry, result, new MemoryCacheEntryOptions()
                .SetSize(1).SetAbsoluteExpiration(TimeSpan.FromMinutes(minutes)));
            return result;
        }
        finally { gate.Release(); }
    }

    public void Dispose()
    {
        cache.Dispose();
        gate.Dispose();
    }
}
