using Infrastructure.Administration;
using Application.Quizzes.Editor;
using Infrastructure.Editor;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Play;

public sealed class PlayMaintenance(ApplicationDbContext db, Attempts attempts, MediaLibrary media, TimeProvider clock)
{
    public async Task<TimeSpan> SettleDueAsync(CancellationToken token)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var next = await db.Attempts.Where(a => a.NextCheck != null).OrderBy(a => a.NextCheck)
            .Select(a => new { a.Id, a.NextCheck }).Take(101).ToArrayAsync(token);
        var due = next.TakeWhile(a => a.NextCheck <= now).Take(100).Select(a => a.Id).ToArray();
        foreach (var id in due)
        {
            try { await attempts.SettleAsync(id, token); }
            catch (EditorException e) when (e.Status == 404) { /* Quiz purged concurrently. */ }
            finally { db.ChangeTracker.Clear(); }
        }
        if (due.Length > 0) return TimeSpan.FromMilliseconds(100);
        if (next.Length == 0) return TimeSpan.FromHours(1);
        return next[0].NextCheck!.Value - now;
    }

    public async Task<int> CleanupAsync(CancellationToken token, int batch = 50, bool expiredOnly = false)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var folded = expiredOnly
            ? await StatisticsRollup.FoldExpiredAsync(db, now, token)
            : await StatisticsRollup.FoldAsync(db, batch * 25, token);
        // Skip any row a request still owns, including a last answer being committed.
        var count = await db.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM catalog_retries WHERE finish_order IN (
                SELECT finish_order FROM catalog_retries WHERE finished_at <= {now - CatalogRetry.Lifetime}
                ORDER BY finished_at LIMIT {batch * 10} FOR UPDATE SKIP LOCKED);
            DELETE FROM live_rooms WHERE id IN (
                SELECT room.id FROM live_rooms room
                JOIN play_runs run ON run.id = room.id
                WHERE run.live AND room.ended_at IS NOT NULL AND run.details_until <= {now}
                ORDER BY run.details_until, room.id LIMIT {batch} FOR UPDATE OF room SKIP LOCKED);
            DELETE FROM attempts WHERE id IN (
                SELECT id FROM attempts WHERE summarized AND finished_at IS NOT NULL AND expires_at <= {now}
                ORDER BY expires_at, id LIMIT {batch * 10} FOR UPDATE SKIP LOCKED);
            """, token);
        var unused = db.QuizVersions.Where(v => v.Retained &&
            !db.PlayRuns.Any(r => r.VersionId == v.Id && (r.Live && r.ClosesAt == null || r.ClosesAt > now ||
                db.Attempts.Any(a => a.RunId == r.Id))));
        var ids = await unused.OrderBy(v => v.PublishedAt).ThenBy(v => v.Id).Select(v => v.Id).Take(batch).ToListAsync(token);
        foreach (var id in ids)
        {
            await using var tx = await db.Database.BeginTransactionAsync(token);
            var quiz = await db.Quizzes.FromSqlInterpolated($"""
                SELECT * FROM quizzes WHERE id = (SELECT quiz_id FROM quiz_versions WHERE id = {id})
                FOR UPDATE SKIP LOCKED
                """).AsNoTracking().SingleOrDefaultAsync(token);
            if (quiz == null) continue;
            var version = await unused.SingleOrDefaultAsync(v => v.Id == id, token);
            if (version == null) continue;
            version.Retained = false;
            if (!await db.QuizWorkspaces.AnyAsync(w => w.PublishedId == id, token))
            {
                version.Payload = null;
                await media.ReplaceLinksAsync(quiz.OwnerId, quiz.Id, id, [], token);
            }
            await db.SaveChangesAsync(token);
            await tx.CommitAsync(token);
            db.ChangeTracker.Clear();
            count++;
        }
        return count + folded;
    }
}
