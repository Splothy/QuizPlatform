using Application.Quizzes.Editor;
using Domain.Quizzes;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Editor;

public sealed class MediaCleanup(ApplicationDbContext db, IMediaStore storage, TimeProvider clock, ILogger<MediaCleanup> logger) : IMediaCleanup
{
    internal bool RetryPending { get; private set; }
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    internal async Task<Guid[]> ReleaseAsync(QuizId[] ids, CancellationToken token)
    {
        // Keep only the code and the 24-hour cooldown after a permanent purge.
        var now = Now;
        var activeCodes = db.PlayRuns.Where(r => ids.Contains(r.QuizId) && (r.ClosesAt > now || r.Live && r.ClosesAt == null) && r.Code != null)
            .Select(r => r.Code);
        await db.ReservedCodes.Where(c => activeCodes.Contains(c.Code))
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.ReleaseAt, now.AddDays(1)), token);
        var quizIds = ids.Select(id => id.Value).ToArray();
        var reports = db.Reports.Where(r => r.QuizId != null && ids.Contains(r.QuizId)).Select(r => r.Id);
        await db.AuditEntries.Where(e => e.TargetId.HasValue && (quizIds.Contains(e.TargetId.Value)
            || reports.Contains(e.TargetId.Value))).ExecuteUpdateAsync(set =>
                set.SetProperty(e => e.Details, (string?)null), token);
        // Lock in the same order for manual and scheduled purges. Check remaining links in a
        // separate statement so READ COMMITTED sees any concurrent purge that just released the lock.
        var released = await db.Database.SqlQuery<Guid>($"""
            SELECT id AS "Value" FROM media_assets
            WHERE id IN (SELECT asset_id FROM media_links WHERE quiz_id = ANY({quizIds}))
            ORDER BY id FOR UPDATE
            """).ToArrayAsync(token);
        if (released.Length == 0) return released;
        await db.MediaAssets.Where(a => released.Contains(a.Id) &&
                !db.MediaLinks.Any(l => l.AssetId == a.Id && !ids.Contains(l.QuizId)))
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.UnusedSince, Now.AddDays(-1)), token);
        return released;
    }

    public Task<int> CleanOwnedAsync(Guid owner, Guid? asset, CancellationToken token)
        => RunAsync(token, owner, asset);

    public async Task<int> RunAsync(CancellationToken token, Guid? owner = null, Guid? only = null,
        Guid[]? released = null, int batch = 100)
    {
        var cutoff = Now.AddDays(-1);
        // Unfinished reservations become eligible only after a day (e.g. process crash).
        var query = db.MediaAssets.AsNoTracking().Where(a => (!a.Uploading || a.CreatedAt <= cutoff) &&
            (a.DeleteLeaseUntil == null || a.DeleteLeaseUntil <= Now) &&
            !db.MediaLinks.Any(l => l.AssetId == a.Id));
        if (released != null) query = query.Where(a => released.Contains(a.Id));
        if (owner.HasValue) query = query.Where(a => a.OwnerId == owner);
        else query = query.Where(a => a.Deleting || a.Uploading || a.UnusedSince <= cutoff ||
            db.Users.Any(u => u.Id == a.OwnerId && u.DeletedAt <= cutoff));
        if (only.HasValue) query = query.Where(a => a.Id == only);
        var candidates = await query.OrderBy(a => a.UnusedSince ?? a.CreatedAt).ThenBy(a => a.Id)
            .Take(batch).Select(a => new { a.Id, a.OwnerId, a.ObjectKey }).ToArrayAsync(token);
        if (only.HasValue && candidates.Length == 0)
        {
            if (await db.MediaAssets.AnyAsync(a => a.Id == only && a.OwnerId == owner, token))
                throw EditorException.Conflict("File is still in use.");
            throw EditorException.Missing();
        }
        var count = 0;
        foreach (var asset in candidates)
        {
            var id = asset.Id;
            // A previous timed-out operation can only complete against its own lease.
            var lease = Now.AddMinutes(2);
            await using (var tx = await db.Database.BeginTransactionAsync(token))
            {
                var ownerLock = owner.HasValue || released != null
                    ? db.Users.FromSqlInterpolated($"""SELECT * FROM "AspNetUsers" WHERE id = {asset.OwnerId} FOR UPDATE""")
                    : db.Users.FromSqlInterpolated($"""SELECT * FROM "AspNetUsers" WHERE id = {asset.OwnerId} FOR UPDATE SKIP LOCKED""");
                if (!await ownerLock.AnyAsync(token))
                {
                    RetryPending = true;
                    continue;
                }
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT pg_advisory_xact_lock(hashtext({asset.ObjectKey}))", token);
                if (!await query.AnyAsync(a => a.Id == id, token))
                {
                    if (only.HasValue) throw EditorException.Conflict("File availability changed.");
                    continue;
                }
                if (await db.MediaAssets.AnyAsync(a => a.Id != id && a.ObjectKey == asset.ObjectKey && !a.Deleting, token))
                {
                    await db.MediaAssets.Where(a => a.Id == id).ExecuteDeleteAsync(token);
                    await tx.CommitAsync(token);
                    count++;
                    continue;
                }
                await db.MediaAssets.Where(a => a.Id == id).ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.Deleting, true).SetProperty(a => a.DeleteLeaseUntil, lease), token);
                await tx.CommitAsync(token);
            }
            try
            {
                // The external request must not hold the owner's row lock or a pooled connection.
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                await storage.DeleteAsync(asset.ObjectKey, timeout.Token);
                count += await db.MediaAssets.Where(a => a.Id == id && a.Deleting && a.DeleteLeaseUntil == lease).ExecuteDeleteAsync(token);
            }
            catch (Exception e) when (!token.IsCancellationRequested)
            {
                // Manual retries are immediate. Automatic retries should not starve later files.
                RetryPending = true;
                DateTime? retry = owner.HasValue ? null : Now.AddMinutes(1);
                await db.MediaAssets.Where(a => a.Id == id && a.DeleteLeaseUntil == lease)
                    .ExecuteUpdateAsync(s => s.SetProperty(a => a.DeleteLeaseUntil, retry), token);
                logger.LogWarning(e, "Media removal deferred for {AssetId}.", id);
                if (only.HasValue) throw new EditorException(503, "File deletion queued for retry.");
            }
        }
        return count;
    }
}
