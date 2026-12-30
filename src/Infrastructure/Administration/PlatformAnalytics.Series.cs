using Application.Administration;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Administration;

public sealed partial class PlatformAnalytics
{
    private sealed record DayRow(DateOnly Day, long Registrations, long Blocks, long Deletions,
        long Users, long Guests, long Created, long Published, long Copies, long Started, long Completed,
        long Repeats, long LiveAttempts, long Graded, double ScoreSum, double Seconds, long Invitations,
        long Games, long Cancelled, long AudienceSum, long Ended, int Peak, int Connected, double GameSeconds,
        long Reconnects, long HostLosses);

    private static AnalyticsMetrics Metrics(DayRow[] rows, long users, long guests)
    {
        var started = rows.Sum(x => x.Started);
        var finished = rows.Sum(x => x.Completed);
        var live = rows.Sum(x => x.LiveAttempts);
        var ended = rows.Sum(x => x.Ended);
        return new(rows.Sum(x => x.Registrations), rows.Sum(x => x.Blocks), rows.Sum(x => x.Deletions),
            users, guests, Average(100d * guests, users + guests), rows.Sum(x => x.Created),
            rows.Sum(x => x.Published), rows.Sum(x => x.Copies), started, finished, rows.Sum(x => x.Repeats),
            started - live, live, Average(100d * finished, started), Average(rows.Sum(x => x.Seconds), finished),
            Average(rows.Sum(x => x.ScoreSum), rows.Sum(x => x.Graded)), rows.Sum(x => x.Invitations),
            rows.Sum(x => x.Games), rows.Sum(x => x.Cancelled), Average(rows.Sum(x => x.AudienceSum), ended),
            rows.Max(x => x.Peak), rows.Max(x => x.Connected), Average(rows.Sum(x => x.GameSeconds), ended),
            rows.Sum(x => x.Reconnects), rows.Sum(x => x.HostLosses));
    }

    private Task<DayRow[]> SeriesAsync(DateOnly first, DateOnly last, DateOnly[] days, CancellationToken token)
    {
        var start = Midnight(first);
        var end = Midnight(last.AddDays(1));
        // A single snapshot sees each attempt on exactly one side of the UNION, even during a fold.
        return db.Database.SqlQuery<DayRow>($"""
            WITH attempts_by_day AS (
                SELECT day, completed AS started, completed, live, repeats, graded, score_sum, seconds
                FROM daily_statistics WHERE day BETWEEN {first} AND {last}
                UNION ALL
                SELECT (a.started_at AT TIME ZONE 'UTC')::date, count(*), count(a.finished_at),
                    count(*) FILTER (WHERE r.live), count(*) FILTER (WHERE a.repeat),
                    count(*) FILTER (WHERE a.finished_at IS NOT NULL AND p.maximum > 0),
                    coalesce(sum(100.0 * a.points / nullif(p.maximum, 0)) FILTER (WHERE a.finished_at IS NOT NULL), 0),
                    sum(greatest(0, extract(epoch FROM a.finished_at - a.started_at)))
                FROM attempts a JOIN play_runs r ON r.id = a.run_id JOIN participants p ON p.id = a.participant_id
                WHERE NOT a.summarized AND a.started_at >= {start} AND a.started_at < {end}
                GROUP BY 1
            ), plays AS (
                SELECT day, sum(started)::bigint AS started, sum(completed)::bigint AS completed,
                    sum(live)::bigint AS live_attempts, sum(repeats)::bigint AS repeats,
                    sum(graded)::bigint AS graded, sum(score_sum) AS score_sum, sum(seconds) AS seconds
                FROM attempts_by_day GROUP BY day
            ), active AS (
                SELECT day, count(DISTINCT player_id) FILTER (WHERE NOT guest) AS users,
                    count(DISTINCT player_id) FILTER (WHERE guest) AS guests
                FROM participants CROSS JOIN LATERAL unnest(active_days) day
                WHERE active_days && {days} AND day BETWEEN {first} AND {last} GROUP BY day
            ), registrations AS (
                SELECT (registered_at AT TIME ZONE 'UTC')::date AS day, count(*) AS registrations
                FROM "AspNetUsers" WHERE registered_at >= {start} AND registered_at < {end} GROUP BY 1
            ), deletions AS (
                SELECT (deleted_at AT TIME ZONE 'UTC')::date AS day, count(*) AS deletions
                FROM "AspNetUsers" WHERE deleted_at >= {start} AND deleted_at < {end} GROUP BY 1
            ), blocks AS (
                SELECT (created_at AT TIME ZONE 'UTC')::date AS day, count(*) AS blocks
                FROM audit_entries WHERE action = 'user.block' AND created_at >= {start} AND created_at < {end} GROUP BY 1
            ), created AS (
                SELECT (q.created_at AT TIME ZONE 'UTC')::date AS day, count(*) AS created, count(w.source_title) AS copies
                FROM quizzes q LEFT JOIN quiz_workspaces w ON w.quiz_id = q.id
                WHERE q.created_at >= {start} AND q.created_at < {end} GROUP BY 1
            ), published AS (
                SELECT (v.published_at AT TIME ZONE 'UTC')::date AS day, count(DISTINCT quiz_id) AS published
                FROM quiz_versions v WHERE published_at >= {start} AND published_at < {end}
                  AND NOT EXISTS (SELECT FROM quiz_versions old WHERE old.quiz_id = v.quiz_id
                      AND old.published_at < v.published_at) GROUP BY 1
            ), invitations AS (
                SELECT (created_at AT TIME ZONE 'UTC')::date AS day, count(*) AS invitations
                FROM play_runs WHERE NOT catalog AND NOT live AND created_at >= {start} AND created_at < {end} GROUP BY 1
            ), games AS (
                SELECT (live_started_at AT TIME ZONE 'UTC')::date AS day, count(*) AS games,
                    count(*) FILTER (WHERE cancelled) AS cancelled, sum(audience) AS audience_sum,
                    count(audience) AS ended, max(audience) AS peak, max(peak_players) AS connected,
                    sum(extract(epoch FROM closes_at - live_started_at))::float8 AS game_seconds,
                    sum(reconnects) AS reconnects, sum(host_losses) AS host_losses
                FROM play_runs WHERE live_started_at >= {start} AND live_started_at < {end} GROUP BY 1
            )
            SELECT day, coalesce(registrations,0) AS registrations, coalesce(blocks,0) AS blocks,
                coalesce(deletions,0) AS deletions, coalesce(users,0) AS users, coalesce(guests,0) AS guests,
                coalesce(created,0) AS created, coalesce(published,0) AS published, coalesce(copies,0) AS copies,
                coalesce(started,0) AS started, coalesce(completed,0) AS completed, coalesce(repeats,0) AS repeats,
                coalesce(live_attempts,0) AS live_attempts, coalesce(graded,0) AS graded,
                coalesce(score_sum,0) AS score_sum, coalesce(seconds,0) AS seconds,
                coalesce(invitations,0) AS invitations, coalesce(games,0) AS games, coalesce(cancelled,0) AS cancelled,
                coalesce(audience_sum,0) AS audience_sum, coalesce(ended,0) AS ended, coalesce(peak,0) AS peak,
                coalesce(connected,0) AS connected, coalesce(game_seconds,0) AS game_seconds,
                coalesce(reconnects,0) AS reconnects, coalesce(host_losses,0) AS host_losses
            FROM unnest({days}) day LEFT JOIN plays USING(day) LEFT JOIN active USING(day)
            LEFT JOIN registrations USING(day) LEFT JOIN deletions USING(day) LEFT JOIN blocks USING(day)
            LEFT JOIN created USING(day) LEFT JOIN published USING(day)
            LEFT JOIN invitations USING(day) LEFT JOIN games USING(day) ORDER BY day
            """).ToArrayAsync(token);
    }
}
