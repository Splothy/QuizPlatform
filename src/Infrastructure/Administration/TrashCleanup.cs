using Application.Common.Interfaces.Services;
using Application.Quizzes;
using Infrastructure.Editor;
using Infrastructure.Persistence;
using Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Administration;

public sealed class TrashCleanup(ApplicationDbContext db, IFileStorage storage, TimeProvider clock, MediaCleanup media, AnalyticsCache cache)
{
    public async Task<int> RunAsync(CancellationToken token, int batch = 20)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var cutoff = now.AddDays(-1);
        var count = await QuizzesAsync(cutoff, batch, token);
        count += await media.RunAsync(token, batch: batch);
        return count + await AccountsAsync(now.AddDays(-30), batch, token);
    }

    internal async Task<int> QuizzesAsync(DateTime cutoff, int batch, CancellationToken token)
    {
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var ids = await db.Quizzes.FromSqlInterpolated($"""
            SELECT * FROM quizzes WHERE deleted_at <= {cutoff}
            ORDER BY deleted_at, id LIMIT {batch} FOR UPDATE SKIP LOCKED
            """).Select(q => q.Id).ToArrayAsync(token);
        if (ids.Length == 0) return 0;

        var changes = new List<IFileStorageChange>();
        try
        {
            var images = await db.QuizImages.AsNoTracking().Where(i => ids.Contains(i.QuizId)).ToListAsync(token);
            foreach (var image in images)
                changes.Add(storage.StageDeletion(QuizImageFilePath.For(image), token));
            await media.ReleaseAsync(ids, token);
            await db.Quizzes.Where(q => ids.Contains(q.Id)).ExecuteDeleteAsync(token);
            await tx.CommitAsync(token);
            cache.Invalidate();
            foreach (var change in changes) change.Complete();
            return ids.Length;
        }
        finally
        {
            foreach (var change in changes) change.Dispose();
        }
    }

    internal async Task<int> AccountsAsync(DateTime cutoff, int batch, CancellationToken token)
    {
        var count = await db.Database.ExecuteSqlInterpolatedAsync($"""
            DELETE FROM "AspNetUsers" WHERE id IN (
                SELECT u.id FROM "AspNetUsers" u
                WHERE u.deleted_at <= {cutoff} AND u.id <> {AccountsConfiguration.OwnerId}
                AND NOT EXISTS (SELECT 1 FROM media_assets a WHERE a.owner_id = u.id)
                AND NOT EXISTS (SELECT 1 FROM quizzes q WHERE q.owner_id = u.id)
                ORDER BY u.deleted_at, u.id LIMIT {batch} FOR UPDATE SKIP LOCKED
            )
            """, token);
        if (count > 0) cache.Invalidate();
        return count;
    }
}
