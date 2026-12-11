using Domain.Quizzes;
using LanguageExt;

namespace Application.Common.Interfaces.Queries;

public interface IQuizImageQueries
{
    Task<Option<IReadOnlyList<QuizImage>>> GetAllAsync(QuizId quizId, CancellationToken cancellationToken);

    Task<Option<QuizImage>> GetByIdAsync(QuizId quizId, QuizImageId imageId, CancellationToken cancellationToken);
}
