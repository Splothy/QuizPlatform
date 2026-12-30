using System.Text.Json;
using Application.Administration;
using Domain.Quizzes.Editor;
using Domain.Quizzes.Play;
using Infrastructure.Editor;
using Infrastructure.Play;
using Microsoft.Extensions.Caching.Memory;

namespace Infrastructure.Live;

// Never retain EF entities, credentials, membership or answers. A run's published content and
// randomized question sequence are fixed for its lifetime. All readers treat the arrays as read-only.
internal sealed record LiveContent(Guid VersionId, QuizDocument Document, Entry[] Layout);

public sealed class LiveContentCache : IDisposable
{
    private const long Budget = 8 * 1024 * 1024;
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = Budget, TrackStatistics = true });
    internal ResourceUsage Usage => new(cache.GetCurrentStatistics()?.CurrentEstimatedSize ?? 0, Budget);
    internal int Count => cache.Count;

    internal LiveContent? Get(Guid id) => cache.Get<LiveContent>(id);

    internal LiveContent Decode(Guid id, Guid versionId, string payload, string layout, bool active, PlayRules rules)
    {
        var content = new LiveContent(versionId, rules.Apply(DocumentCodec.Decode(payload)),
            JsonSerializer.Deserialize<Entry[]>(layout, AttemptSession.Json)!);
        // Charge an estimate including decoded strings and per-question collections.
        var cost = 4L * (payload.Length + layout.Length) + 1024L * (content.Layout.Length + 1);
        if (active && cost <= Budget)
            cache.Set(id, content, new MemoryCacheEntryOptions().SetSize(cost)
                .SetSlidingExpiration(TimeSpan.FromMinutes(5)));
        return content;
    }

    internal void Remove(Guid id) => cache.Remove(id);
    public void Dispose() => cache.Dispose();
}
