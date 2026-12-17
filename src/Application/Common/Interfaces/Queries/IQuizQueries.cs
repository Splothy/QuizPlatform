using Domain.Quizzes;
using LanguageExt;

namespace Application.Common.Interfaces.Queries;

public sealed record QuizListItem(Quiz Quiz, int QuestionCount);

public interface IQuizQueries
{
    Task<IReadOnlyList<QuizListItem>> GetAllAsync(CancellationToken cancellationToken);

    Task<Option<Quiz>> GetByIdAsync(QuizId id, CancellationToken cancellationToken);
}
