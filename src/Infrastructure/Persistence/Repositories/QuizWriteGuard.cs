using Application.Common.Interfaces.Services;
using Application.Quizzes.Exceptions;
using Domain.Quizzes;
using Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Persistence.Repositories;

public sealed class QuizWriteGuard(ApplicationDbContext db, ICurrentAccount actor, TimeProvider clock)
{
    // Read committed plus an owner row lock serializes quota checks across parallel requests.
    private Task<Account?> LockOwnerAsync(Guid id, CancellationToken token)
        => db.Users.FromSqlInterpolated($"""SELECT * FROM "AspNetUsers" WHERE id = {id} FOR UPDATE""")
            .AsNoTracking().SingleOrDefaultAsync(token);

    public async Task CheckCreationAsync(Quiz quiz, CancellationToken token)
    {
        var user = await LockOwnerAsync(quiz.OwnerId, token);
        if (user == null || user.Id != actor.Id || !SessionStore.Available(user, clock.GetUtcNow().UtcDateTime))
            throw new QuizLimitException("Account unavailable.");
        var settings = await db.PlatformSettings.AsNoTracking().SingleAsync(token);
        if (quiz.Questions.Count > (user.QuestionLimit ?? settings.QuestionLimit))
            throw new QuizLimitException("Too many questions for this account.");
        if (await db.Quizzes.CountAsync(q => q.OwnerId == user.Id, token) >= (user.QuizLimit ?? settings.QuizLimit))
            throw new QuizLimitException("The quiz quota includes drafts and trash.");
    }

    public async Task<bool> LockEditableAsync(QuizId id, CancellationToken token)
    {
        var ownerId = await db.Quizzes.Where(q => q.Id == id && q.DeletedAt == null &&
            (actor.IsAdministrator || q.OwnerId == actor.Id)).Select(q => (Guid?)q.OwnerId).SingleOrDefaultAsync(token);
        if (ownerId == null) return false;
        var user = await LockOwnerAsync(ownerId.Value, token);
        if (user == null || user.DeletedAt != null ||
            (!actor.IsAdministrator && user.BlockedUntil > clock.GetUtcNow().UtcDateTime)) return false;
        return await db.Quizzes.FromSqlInterpolated($"SELECT * FROM quizzes WHERE id = {id.Value} FOR UPDATE")
            .AnyAsync(q => q.DeletedAt == null && q.ReviewRequestedAt == null, token);
    }

    public async Task CheckStorageAsync(QuizImage image, CancellationToken token)
    {
        var owner = await (from q in db.Quizzes
                           join u in db.Users on q.OwnerId equals u.Id
                           where q.Id == image.QuizId
                           select new { u.Id, u.StorageMb }).SingleAsync(token);
        var limit = owner.StorageMb ?? await db.PlatformSettings.Select(s => s.StorageMb).SingleAsync(token);
        var used = await db.QuizImages.Where(i => i.Quiz!.OwnerId == owner.Id && i.Id != image.Id)
            .SumAsync(i => i.SizeBytes, token);
        used += await db.MediaAssets.Where(a => a.OwnerId == owner.Id).SumAsync(a => a.SizeBytes, token);
        if (used + image.SizeBytes > limit * 1024L * 1024)
            throw new QuizLimitException("Image storage limit exceeded.");
    }
}
