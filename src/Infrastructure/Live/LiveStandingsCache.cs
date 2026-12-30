using Domain.Quizzes.Live;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;

namespace Infrastructure.Live;

internal sealed record Leader(int Place, string Name, string[] Avatar, long Points);

// A snapshot contains no EF entities, credentials, private names, answers or attempt IDs.
internal sealed record LiveStandings(Guid VersionId, long Revision, Phase Phase, Guid QuestionId,
    int Total, IReadOnlyDictionary<Guid, int> Places, Leader[] Top)
{
    internal static LiveStandings Create(LiveRound game, IEnumerable<LiveSeat> seats)
    {
        var ranked = LiveSeat.Rank(seats);
        var places = new Dictionary<Guid, int>(ranked.Length);
        for (var i = 0; i < ranked.Length; i++) places.Add(ranked[i].Id, i + 1);
        var top = ranked.Take(game.Room.Phase == Phase.Finished ? 3 : 5)
            .Select((s, i) => new Leader(i + 1, s.Name, [.. s.Avatar], s.Points)).ToArray();
        return new(game.Run.VersionId, game.Room.Revision, game.Room.Phase, game.Current.Id,
            game.Layout.Length, places, top);
    }
}

public sealed class LiveStandingsCache(TimeProvider clock) : IDisposable
{
    private const long Budget = 1024 * 1024;
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = Budget });

    internal LiveStandings? Get(Guid id) => cache.Get<LiveStandings>(id);
    internal void Remove(Guid id) => cache.Remove(id);

    internal void Set(Guid id, LiveStandings standings)
    {
        var cost = 512L + 64L * standings.Places.Count + standings.Top.Sum(s =>
            128L + 2L * s.Name.Length + s.Avatar.Sum(a => 32L + 2L * a.Length));
        if (cost > Budget) return;
        // Release even if the final burst is the last traffic on the server.
        var ttl = standings.Phase == Phase.Finished ? TimeSpan.FromSeconds(10) : TimeSpan.FromMinutes(5);
        var expiry = new CancellationTokenSource(ttl, clock);
        cache.Set(id, standings, new MemoryCacheEntryOptions().SetSize(cost)
            .AddExpirationToken(new CancellationChangeToken(expiry.Token))
            .RegisterPostEvictionCallback(static (_, _, _, state) => ((CancellationTokenSource)state!).Dispose(), expiry));
    }

    public void Dispose() => cache.Dispose();
}
