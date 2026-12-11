using Domain.Quizzes;
using LanguageExt;

namespace Application.Common.Interfaces.Queries;

public interface IQuizQueries
{
    Task<IReadOnlyList<Quiz>> GetAllAsync(CancellationToken cancellationToken);

    Task<Option<Quiz>> GetByIdAsync(QuizId id, CancellationToken cancellationToken);
}
