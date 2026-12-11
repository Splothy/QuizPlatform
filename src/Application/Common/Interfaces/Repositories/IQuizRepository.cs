using Domain.Quizzes;
using LanguageExt;

namespace Application.Common.Interfaces.Repositories;

public interface IQuizRepository
{
    Task<Option<Quiz>> GetByTitleAsync(string title, CancellationToken cancellationToken);

    Task<Option<Quiz>> GetForUpdateAsync(QuizId id, CancellationToken cancellationToken);

    Task<bool> TryAddAsync(Quiz quiz, CancellationToken cancellationToken);

    Task<bool> TrySaveUpdateAsync(CancellationToken cancellationToken);

    Task<bool> IsThereAQuizAnIdAsync(QuizId id, CancellationToken cancellationToken);

    Task<bool> SaveQuizImageAsync(QuizImage quizImage, CancellationToken cancellationToken);

    Task<bool> DeleteAsync(QuizId id, CancellationToken cancellationToken);
}
