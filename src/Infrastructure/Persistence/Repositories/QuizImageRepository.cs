using Application.Common.Interfaces.Repositories;
using Application.Common.Interfaces.Services;
using Domain.Quizzes;
using Infrastructure.Administration;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using static LanguageExt.Prelude;

namespace Infrastructure.Persistence.Repositories;

public sealed class QuizImageRepository(ApplicationDbContext context, QuizWriteGuard guard, AdminAudit audit) : IQuizImageRepository
{
    public async Task<Option<QuizImage>> GetForUpdateAsync(
        QuizId quizId, QuizImageId imageId, CancellationToken cancellationToken)
    {
        if (!await guard.LockEditableAsync(quizId, cancellationToken)) return Option<QuizImage>.None;
        return Optional(await context.QuizImages.SingleOrDefaultAsync(
            image => image.QuizId == quizId && image.Id == imageId, cancellationToken));
    }

    public async Task SaveReplacementAsync(QuizImage image, CancellationToken cancellationToken)
    {
        await guard.CheckStorageAsync(image, cancellationToken);
        audit.Record("image.replace", image.QuizId.Value, image.Id.ToString());
        // Issue an UPDATE and acquire the row lock even when the file name stays the same.
        context.Entry(image).Property(item => item.OriginalName).IsModified = true;
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(QuizImage image, CancellationToken cancellationToken)
    {
        audit.Record("image.delete", image.QuizId.Value, image.Id.ToString());
        context.QuizImages.Remove(image);
        await context.SaveChangesAsync(cancellationToken);
    }
}
