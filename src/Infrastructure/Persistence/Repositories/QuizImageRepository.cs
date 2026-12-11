using Application.Common.Interfaces.Repositories;
using Domain.Quizzes;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using static LanguageExt.Prelude;

namespace Infrastructure.Persistence.Repositories;

public sealed class QuizImageRepository(ApplicationDbContext context) : IQuizImageRepository
{
    public async Task<Option<QuizImage>> GetForUpdateAsync(
        QuizId quizId, QuizImageId imageId, CancellationToken cancellationToken)
        => Optional(await context.QuizImages.SingleOrDefaultAsync(
            image => image.QuizId == quizId && image.Id == imageId, cancellationToken));

    public async Task SaveReplacementAsync(QuizImage image, CancellationToken cancellationToken)
    {
        // Issue an UPDATE and acquire the row lock even when the file name stays the same.
        context.Entry(image).Property(item => item.OriginalName).IsModified = true;
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(QuizImage image, CancellationToken cancellationToken)
    {
        context.QuizImages.Remove(image);
        await context.SaveChangesAsync(cancellationToken);
    }
}
