using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Administration;

internal static class StatisticsRollup
{
    // A single statement claims, marks (or removes) and counts a batch. On failure all changes roll back.
    private const string Ready = """
        WITH ready AS (
            SELECT a.id FROM attempts a
            JOIN play_runs r ON r.id = a.run_id JOIN quizzes q ON q.id = r.quiz_id
            WHERE NOT a.summarized AND a.finished_at IS NOT NULL

        """;

    private const string LockRows = """
            FOR UPDATE OF a SKIP LOCKED FOR KEY SHARE OF q SKIP LOCKED
        ), marked AS (

        """;

    private const string Totals = """
                WHERE a.id = ready.id AND NOT a.summarized
                RETURNING a.run_id, a.participant_id, a.started_at, a.finished_at, a.points, a.repeat
            )
            INSERT INTO daily_statistics AS d (day, quiz_id, completed, live, repeats, graded, score_sum, seconds)
            SELECT (a.started_at AT TIME ZONE 'UTC')::date, r.quiz_id, count(*),
                count(*) FILTER (WHERE r.live), count(*) FILTER (WHERE a.repeat),
                count(*) FILTER (WHERE p.maximum > 0),
                coalesce(sum(100.0 * a.points / nullif(p.maximum, 0)), 0),
                sum(greatest(0, extract(epoch FROM a.finished_at - a.started_at)))
            FROM marked a JOIN participants p ON p.id = a.participant_id
            JOIN play_runs r ON r.id = a.run_id
            GROUP BY 1, 2 ORDER BY 1, 2
            ON CONFLICT (day, quiz_id) DO UPDATE SET
                completed = d.completed + excluded.completed, live = d.live + excluded.live,
                repeats = d.repeats + excluded.repeats, graded = d.graded + excluded.graded,
                score_sum = d.score_sum + excluded.score_sum, seconds = d.seconds + excluded.seconds
            """;

    internal static Task<int> FoldAsync(ApplicationDbContext db, int batch, CancellationToken token)
        => db.Database.ExecuteSqlRawAsync(Ready + " ORDER BY a.started_at, a.id LIMIT {0} " + LockRows +
            " UPDATE attempts a SET summarized = TRUE FROM ready " + Totals, [batch], token);

    // During a sustained live session skip all fresh attempts. DELETE RETURNING avoids first
    // rewriting the expired payload and then immediately deleting the same row.
    internal static Task<int> FoldExpiredAsync(ApplicationDbContext db, DateTime now, CancellationToken token)
        => db.Database.ExecuteSqlRawAsync(Ready + " AND a.expires_at <= {0} ORDER BY a.expires_at, a.id LIMIT 10 " +
            LockRows + " DELETE FROM attempts a USING ready " + Totals, [now], token);
}
