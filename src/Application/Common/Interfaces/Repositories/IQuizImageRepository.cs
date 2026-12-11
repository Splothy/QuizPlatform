using Domain.Quizzes;
using LanguageExt;

namespace Application.Common.Interfaces.Repositories;

public interface IQuizImageRepository
{
    Task<Option<QuizImage>> GetForUpdateAsync(QuizId quizId, QuizImageId imageId, CancellationToken cancellationToken);
    Task SaveReplacementAsync(QuizImage image, CancellationToken cancellationToken);
    Task DeleteAsync(QuizImage image, CancellationToken cancellationToken);
}
