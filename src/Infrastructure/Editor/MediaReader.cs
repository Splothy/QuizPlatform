using System.Collections.Concurrent;
using Application.Quizzes.Editor;
using Domain.Quizzes.Editor;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace Infrastructure.Editor;

// MediaLibrary authorizes each caller first. Only immutable object bytes can be shared.
public sealed class MediaReader(IServiceScopeFactory scopes, IMediaStore storage, TimeProvider clock) : IDisposable
{
    private readonly ConcurrentDictionary<string, Lazy<Task<byte[]>>> pending = new();
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(2);
    private const long Budget = 4 * 1024 * 1024;
    private readonly Lock admission = new();
    private readonly MemoryCache recent = new(new MemoryCacheOptions
    {
        SizeLimit = Budget, TrackStatistics = true,
        ExpirationScanFrequency = Idle
    });

    internal Task<byte[]> ReadAsync(string key, CancellationToken token, bool playing = false)
    {
        token.ThrowIfCancellationRequested();
        if (playing && recent.Get<byte[]>(key) is { } bytes) return Task.FromResult(bytes);
        var read = pending.GetOrAdd(key, k => new Lazy<Task<byte[]>>(() => FetchAsync(k, playing)));
        return read.Value.WaitAsync(token);
    }

    private async Task<byte[]> FetchAsync(string key, bool playing)
    {
        try
        {
            // Another wave may have completed between the first lookup and acquiring this entry.
            if (playing && recent.Get<byte[]>(key) is { } cached) return cached;
            // The first browser can leave while others still need the file.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var now = clock.GetUtcNow();
            var month = now.Year * 100 + now.Month;
            await using (var scope = scopes.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO storage_usage (id, reads, writes) VALUES ({month}, 1, 0)
                    ON CONFLICT (id) DO UPDATE SET reads = storage_usage.reads + 1
                    """, timeout.Token);
            }
            var bytes = await storage.ReadAsync(key, timeout.Token);
            if (playing && bytes.Length is > 0 and <= QuizLimits.ImageBytes)
                Remember(key, bytes);
            return bytes;
        }
        catch (Exception e) when (e is IOException or Amazon.Runtime.AmazonClientException
            or Amazon.Runtime.AmazonServiceException or HttpRequestException or OperationCanceledException)
        {
            throw new EditorException(503, "Media temporarily unavailable.");
        }
        finally { pending.TryRemove(key, out _); }
    }

    private void Remember(string key, byte[] bytes)
    {
        // Make room before insertion. Otherwise MemoryCache rejects the new question's
        // images while it schedules eviction, forcing another read for the next players.
        var cost = bytes.Length + 256L;
        lock (admission)
        {
            if (recent.GetCurrentStatistics()?.CurrentEstimatedSize + cost > Budget)
                recent.Compact(0.2);
            recent.Set(key, bytes, new MemoryCacheEntryOptions().SetSize(cost)
                .SetSlidingExpiration(Idle).SetAbsoluteExpiration(TimeSpan.FromSeconds(15)));
        }
    }

    public void Dispose() => recent.Dispose();
}
