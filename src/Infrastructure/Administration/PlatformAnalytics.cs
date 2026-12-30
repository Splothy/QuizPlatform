using System.Data;
using Application.Administration;
using Domain.Quizzes.Live;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Administration;

public sealed partial class PlatformAnalytics(ApplicationDbContext db, AnalyticsCache cache, TimeProvider clock)
    : IPlatformAnalytics
{
    private static DateTime Midnight(DateOnly day) => day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
    private static DateOnly[] Days(DateOnly first, DateOnly last)
        => Enumerable.Range(0, last.DayNumber - first.DayNumber + 1).Select(first.AddDays).ToArray();
    private static double? Average(double sum, long count) => count == 0 ? null : Math.Round(sum / count, 2);

    public async Task<OnlinePlayers> OnlineAsync(CancellationToken token)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var rooms = db.LiveRooms.Where(r => r.EndedAt == null);
        var counts = await rooms.GroupBy(_ => 1).Select(g => new
        {
            Rooms = g.Count(), Games = g.Count(r => r.Phase != Phase.Lobby),
            Hosts = g.Count(r => r.HostConnection != null)
        }).SingleOrDefaultAsync(token);
        if (counts == null) return new(now, 0, 0, 0, 0);
        var players = await db.LiveSeats.Where(s => s.Connection != null && !s.Removed && !s.Blocked &&
            rooms.Any(r => r.Id == s.RunId)).Select(s => s.PlayerId).Distinct().CountAsync(token);
        return new(now, counts.Rooms, counts.Games, players, counts.Hosts);
    }

    public async Task<AnalyticsReport> ReportAsync(AnalyticsFilter filter, CancellationToken token)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var (from, to) = filter.Resolve(today);
        return await cache.GetAsync((today, from, to), 5, async () =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            // One snapshot even when a cleanup batch commits between the reads.
            await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
            var previous = from.AddDays(from.DayNumber - to.DayNumber - 1);
            var days = Days(previous, to);
            var currentDays = Days(from, to);
            var inventory = await InventoryAsync(today, now, token);
            var daily = await SeriesAsync(previous, to, days, token);
            var unique = await UniqueAsync(currentDays, Days(previous, from.AddDays(-1)), token);
            var top = await PopularAsync(currentDays, token);
            var hours = await db.PlayRuns.Where(r => r.LiveStartedAt >= Midnight(from) &&
                    r.LiveStartedAt < Midnight(to.AddDays(1)))
                .GroupBy(r => r.LiveStartedAt!.Value.Hour)
                .Select(g => new AnalyticsHour(g.Key, g.LongCount())).ToArrayAsync(token);
            await snapshot.CommitAsync(token);

            AnalyticsPeriod Period(DateOnly start, DateOnly end, long users, long guests)
                => new(start, end, Metrics(daily.Where(x => x.Day >= start && x.Day <= end).ToArray(), users, guests));
            PopularItem[] Ranking(string kind) => top.Where(x => x.Kind == kind)
                .OrderByDescending(x => x.Players).ThenBy(x => x.Id)
                .Select(x => new PopularItem(x.Id, x.Name, x.Players)).ToArray();
            return new AnalyticsReport(now, inventory,
                Period(from, to, unique.Users, unique.Guests),
                Period(previous, from.AddDays(-1), unique.PreviousUsers, unique.PreviousGuests),
                daily.Where(x => x.Day >= from).Select(x => new AnalyticsDay(x.Day,
                    Metrics([x], x.Users, x.Guests))).ToArray(),
                Ranking("quiz"), Ranking("category"),
                hours.OrderByDescending(x => x.Games).ThenBy(x => x.Hour).ToArray());
        }, token);
    }

    private sealed record Unique(long Users, long Guests, long PreviousUsers, long PreviousGuests);

    private Task<Unique> UniqueAsync(DateOnly[] current, DateOnly[] previous, CancellationToken token)
        => db.Database.SqlQuery<Unique>($"""
            SELECT count(DISTINCT player_id) FILTER (WHERE NOT guest AND active_days && {current}) AS users,
                   count(DISTINCT player_id) FILTER (WHERE guest AND active_days && {current}) AS guests,
                   count(DISTINCT player_id) FILTER (WHERE NOT guest AND active_days && {previous}) AS previous_users,
                   count(DISTINCT player_id) FILTER (WHERE guest AND active_days && {previous}) AS previous_guests
            FROM participants WHERE active_days && {current} OR active_days && {previous}
            """).SingleAsync(token);

    private sealed record Ranked(string Kind, Guid Id, string Name, long Players);

    private Task<Ranked[]> PopularAsync(DateOnly[] days, CancellationToken token)
        => db.Database.SqlQuery<Ranked>($"""
            WITH players AS (
                SELECT DISTINCT p.quiz_id, p.player_id
                FROM participants p JOIN quizzes q ON q.id = p.quiz_id
                WHERE q.deleted_at IS NULL AND p.active_days && {days}
            ), top_quizzes AS (
                SELECT quiz_id, count(*) AS players FROM players
                GROUP BY quiz_id ORDER BY players DESC, quiz_id LIMIT 10
            ), top_categories AS (
                SELECT category_id, count(DISTINCT p.player_id) AS players
                FROM players p JOIN quiz_workspaces w ON w.quiz_id = p.quiz_id
                JOIN quiz_versions v ON v.id = w.published_id
                CROSS JOIN LATERAL unnest(v.category_ids) category_id
                GROUP BY category_id ORDER BY players DESC, category_id LIMIT 10
            )
            SELECT 'quiz' AS kind, q.id, coalesce(w.display_title, q.title) AS name, t.players
            FROM top_quizzes t JOIN quizzes q ON q.id = t.quiz_id
            LEFT JOIN quiz_workspaces w ON w.quiz_id = q.id
            UNION ALL
            SELECT 'category', c.id, c.name, t.players FROM top_categories t JOIN categories c ON c.id = t.category_id
            """).ToArrayAsync(token);

    private sealed record Active(long Daily, long Weekly, long Monthly);
    private sealed record Stock(long Quizzes, long Published, long Private, long Drafts, long Copies, double? Average);
    private sealed record QuestionType(string Kind, long Total);

    private async Task<AnalyticsInventory> InventoryAsync(DateOnly today, DateTime now, CancellationToken token)
    {
        var users = await db.Users.Where(u => u.EmailConfirmed)
            .GroupBy(u => new { u.ProfileType, u.RegistrationMethod, Deleted = u.DeletedAt != null, Blocked = u.BlockedUntil > now })
            .Select(g => new { g.Key.ProfileType, g.Key.RegistrationMethod, g.Key.Deleted, g.Key.Blocked, Total = g.LongCount() })
            .ToListAsync(token);
        var present = users.Where(u => !u.Deleted).ToArray();
        var active = await db.Database.SqlQuery<Active>($"""
            SELECT count(DISTINCT player_id) FILTER (WHERE active_days @> ARRAY[{today}]) AS daily,
                count(DISTINCT player_id) FILTER (WHERE active_days && {Days(today.AddDays(-6), today)}) AS weekly,
                count(DISTINCT player_id) AS monthly
            FROM participants WHERE NOT guest AND active_days && {Days(today.AddDays(-29), today)}
            """).SingleAsync(token);
        var stock = await db.Database.SqlQueryRaw<Stock>("""
            SELECT count(*) AS quizzes, count(w.published_id) AS published,
                count(*) FILTER (WHERE v.visibility = 'private') AS private,
                count(*) FILTER (WHERE w.published_id IS NULL) AS drafts,
                count(w.source_title) AS copies,
                round(avg(coalesce(w.question_count, (SELECT count(*) FROM questions WHERE quiz_id = q.id))), 2)::float8 AS average
            FROM quizzes q LEFT JOIN quiz_workspaces w ON w.quiz_id = q.id
            LEFT JOIN quiz_versions v ON v.id = w.published_id WHERE q.deleted_at IS NULL
            """).SingleAsync(token);
        var types = await db.Database.SqlQueryRaw<QuestionType>("""
            SELECT kind, sum(n)::bigint AS total FROM (
                SELECT item.key AS kind, sum(item.value::int) AS n
                FROM quiz_workspaces w JOIN quizzes q ON q.id = w.quiz_id
                CROSS JOIN LATERAL jsonb_each_text(w.question_types) item
                WHERE q.deleted_at IS NULL GROUP BY 1
                UNION ALL
                SELECT 'legacy', count(*) FROM questions i JOIN quizzes q ON q.id = i.quiz_id
                WHERE q.deleted_at IS NULL AND NOT EXISTS (SELECT FROM quiz_workspaces w WHERE w.quiz_id = q.id)
            ) t WHERE n > 0 GROUP BY kind
            """).ToDictionaryAsync(x => x.Kind, x => x.Total, token);
        return new(present.Sum(x => x.Total), present.Where(x => x.Blocked).Sum(x => x.Total),
            users.Where(x => x.Deleted).Sum(x => x.Total), active.Daily, active.Weekly, active.Monthly,
            present.GroupBy(x => x.ProfileType).ToDictionary(g => g.Key.ToString(), g => g.Sum(x => x.Total)),
            present.GroupBy(x => x.RegistrationMethod ?? "unknown").ToDictionary(g => g.Key, g => g.Sum(x => x.Total)),
            stock.Quizzes, stock.Published, stock.Private, stock.Drafts, stock.Copies, stock.Average, types);
    }
}
