using Domain.Quizzes;
using LanguageExt;

namespace Application.Common.Interfaces.Repositories;

public interface IQuizRepository
{
    Task<Option<Quiz>> GetByTitleAsync(string title, CancellationToken cancellationToken);

    Task<bool> TryAddAsync(Quiz quiz, CancellationToken cancellationToken);
}
