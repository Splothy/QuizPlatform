using Infrastructure.Editor;
using Infrastructure.Persistence;
using Infrastructure.Play;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Administration;

public enum CleanupMode { Idle, Busy, Live, AlreadyRunning }

public sealed record CleanupResult(CleanupMode Mode, int Batches, int Processed, bool Deferred);

public sealed class AdaptiveCleanup(ApplicationDbContext db, PlayMaintenance play, TrashCleanup trash,
    MediaCleanup media, EditorActivity activity, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // A room belonging to a quiz past the trash deadline must not prevent its own removal.
    private Task<bool> LiveAsync(CancellationToken token)
    {
        var cutoff = Now.AddDays(-1);
        return db.LiveRooms.AnyAsync(room => room.EndedAt == null &&
            db.PlayRuns.Any(run => run.Id == room.Id &&
                db.Quizzes.Any(q => q.Id == run.QuizId && !(q.DeletedAt <= cutoff))), token);
    }

    private async Task<CleanupMode> ModeAsync(CancellationToken token)
    {
        if (await LiveAsync(token)) return CleanupMode.Live;
        return activity.Recent || await db.Attempts.AnyAsync(a => a.FinishedAt == null, token)
            ? CleanupMode.Busy : CleanupMode.Idle;
    }

    private Task<bool> UrgentAsync(CancellationToken token)
        => db.LiveRooms.AnyAsync(r => r.EndedAt == null && r.Deadline <= Now.AddSeconds(5), token);

    private Task<bool> ShouldYieldAsync(CleanupMode mode, CancellationToken token)
        => mode == CleanupMode.Live ? UrgentAsync(token) : LiveAsync(token);

    public async Task<CleanupResult> RunAsync(CancellationToken token, bool catchUp = false)
    {
        // Atomic expiring claim. No open transaction or rented connection across pauses or R2 calls.
        var owner = Guid.NewGuid();
        var claimed = await db.CleanupLeases.Where(l => l.Id == 1 && (l.Until == null || l.Until <= Now))
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.Owner, owner)
                .SetProperty(l => l.Until, Now.AddMinutes(3)), token);
        if (claimed == 0) return new(CleanupMode.AlreadyRunning, 0, 0, true);

        var started = clock.GetTimestamp();
        var processed = 0;
        var batches = 0;
        var mode = CleanupMode.Idle;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(90));
        var ct = limit.Token;
        try
        {
            do
            {
                mode = await ModeAsync(ct);
                var size = mode == CleanupMode.Idle ? 20 : 1;
                var count = await ExpiredAsync(mode == CleanupMode.Live ? 8 : size * 10, ct);
                batches++;
                processed += count;
                // Continuous games should not starve old records. After a sustained delay,
                // allow one small pass outside the last seconds of any timed round.
                if (mode == CleanupMode.Live && (!catchUp || await UrgentAsync(ct)))
                    return new(mode, batches, processed, true);

                var before = processed;
                processed += await play.CleanupAsync(ct, size, expiredOnly: mode == CleanupMode.Live);
                if (await ShouldYieldAsync(mode, ct)) return new(CleanupMode.Live, batches, processed, true);
                if (activity.Recent) size = 1;
                processed += await trash.QuizzesAsync(Now.AddDays(-1), size, ct);
                if (await ShouldYieldAsync(mode, ct)) return new(CleanupMode.Live, batches, processed, true);
                processed += await media.RunAsync(ct, batch: Math.Min(4, size));
                if (await ShouldYieldAsync(mode, ct)) return new(CleanupMode.Live, batches, processed, true);
                processed += await trash.AccountsAsync(Now.AddDays(-30), size, ct);
                if (mode == CleanupMode.Live) return new(mode, batches, processed, true);

                if (count == 0 && processed == before) return new(mode, batches, processed, media.RetryPending);
                if (size == 1) await Task.Delay(TimeSpan.FromMilliseconds(200), clock, ct);
            } while (clock.GetElapsedTime(started) < TimeSpan.FromSeconds(45));
            return new(mode, batches, processed, true);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !token.IsCancellationRequested)
        {
            return new(mode, batches, processed, true);
        }
        finally
        {
            await db.CleanupLeases.Where(l => l.Id == 1 && l.Owner == owner).ExecuteUpdateAsync(set =>
                set.SetProperty(l => l.Owner, (Guid?)null).SetProperty(l => l.Until, (DateTime?)null),
                CancellationToken.None);
        }
    }

    // Lock the current row before deleting it. Reading a notice near its deadline can extend its lifetime.
    private Task<int> ExpiredAsync(int size, CancellationToken token)
    {
        var now = Now;
        return db.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM email_challenges WHERE id IN (
                SELECT id FROM email_challenges WHERE expires_at <= {now}
                ORDER BY expires_at, id LIMIT {size} FOR UPDATE SKIP LOCKED);
            DELETE FROM sessions WHERE id IN (
                SELECT id FROM sessions WHERE expires_at <= {now}
                ORDER BY expires_at, id LIMIT {size} FOR UPDATE SKIP LOCKED);
            DELETE FROM notices WHERE id IN (
                SELECT id FROM notices WHERE expires_at <= {now}
                  AND ((read_at IS NULL AND created_at <= {now.AddDays(-30)}) OR read_at <= {now.AddDays(-7)})
                ORDER BY expires_at, id LIMIT {size} FOR UPDATE SKIP LOCKED);
            DELETE FROM reserved_codes WHERE code IN (
                SELECT code FROM reserved_codes WHERE release_at <= {now}
                ORDER BY release_at, code LIMIT {size} FOR UPDATE SKIP LOCKED);
            """, token);
    }
}
