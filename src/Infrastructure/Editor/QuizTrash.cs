using Infrastructure.Administration;
using Application.Common.Interfaces.Services;
using Application.Quizzes;
using Application.Quizzes.Editor;
using Domain.Quizzes;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Editor;

public sealed class QuizTrash(ApplicationDbContext db, ICurrentAccount actor, TimeProvider clock,
    IFileStorage files, MediaCleanup media, AnalyticsCache cache) : IQuizTrash
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private async Task<Quiz> LockAsync(Guid id, bool inTrash, CancellationToken token)
    {
        var quiz = await db.Quizzes.FromSqlInterpolated($"SELECT * FROM quizzes WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(q => q.OwnerId == actor.Id, token) ?? throw EditorException.Missing();
        if (quiz.DeletedWithOwner || (quiz.DeletedAt != null) != inTrash || quiz.DeletedAt <= Now.AddDays(-1))
            throw EditorException.Missing();
        if (quiz.ReviewRequestedAt != null) throw EditorException.Conflict("Withdraw the review first.");
        return quiz;
    }

    public async Task MoveAsync(Guid id, CancellationToken token)
    {
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var quiz = await LockAsync(id, false, token);
        quiz.MoveToTrash(Now);
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
    }

    public async Task RestoreAsync(Guid id, CancellationToken token)
    {
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var quiz = await LockAsync(id, true, token);
        quiz.Restore();
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
    }

    public async Task PurgeAsync(Guid id, CancellationToken token)
    {
        Guid[] released;
        var changes = new List<IFileStorageChange>();
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(token);
            var quiz = await LockAsync(id, true, token);
            if (await db.PlayRuns.AnyAsync(r => r.QuizId == quiz.Id && r.Live && r.ClosesAt == null, token) ||
                await db.Attempts.AnyAsync(a => a.FinishedAt == null && db.PlayRuns.Any(r => r.Id == a.RunId && r.QuizId == quiz.Id), token))
                throw EditorException.Conflict("This quiz still has dependent activity.");
            var images = await db.QuizImages.Where(i => i.QuizId == quiz.Id).ToListAsync(token);
            foreach (var image in images) changes.Add(files.StageDeletion(QuizImageFilePath.For(image), token));
            released = await media.ReleaseAsync([quiz.Id], token);
            await db.Quizzes.Where(q => q.Id == quiz.Id).ExecuteDeleteAsync(token);
            await tx.CommitAsync(token);
            cache.Invalidate();
            foreach (var change in changes) change.Complete();
        }
        finally
        {
            foreach (var change in changes) change.Dispose();
        }
        if (released.Length > 0) await media.RunAsync(token, released: released);
    }
}
