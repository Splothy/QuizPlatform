using Application.Common.Interfaces.Queries;
using Application.Common.Interfaces.Services;
using Domain.Quizzes;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using static LanguageExt.Prelude;

namespace Infrastructure.Persistence.Queries;

public sealed class QuizImageQueries(ApplicationDbContext context, ICurrentAccount account) : IQuizImageQueries
{
    public async Task<Option<IReadOnlyList<QuizImage>>> GetAllAsync(
        QuizId quizId, CancellationToken cancellationToken)
    {
        var images = await context.Quizzes.AsNoTracking()
            .Where(quiz => quiz.Id == quizId && quiz.DeletedAt == null && (account.IsAdministrator || quiz.OwnerId == account.Id))
            .Select(quiz => quiz.Images
                .OrderBy(image => image.OriginalName)
                .ThenBy(image => image.Id)
                .ToList())
            .SingleOrDefaultAsync(cancellationToken);

        return Optional<IReadOnlyList<QuizImage>>(images);
    }

    public async Task<Option<QuizImage>> GetByIdAsync(
        QuizId quizId, QuizImageId imageId, CancellationToken cancellationToken)
    {
        var image = await context.QuizImages.AsNoTracking()
            .SingleOrDefaultAsync(item => item.QuizId == quizId && item.Id == imageId && item.Quiz!.DeletedAt == null &&
                (account.IsAdministrator || item.Quiz!.OwnerId == account.Id), cancellationToken);

        return Optional(image);
    }
}
