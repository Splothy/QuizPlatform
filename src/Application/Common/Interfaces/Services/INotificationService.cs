using Domain.Quizzes;

namespace Application.Common.Interfaces.Services;

public interface INotificationService
{
    Task NotifyQuizCreatedAsync(QuizId id, string title, CancellationToken cancellationToken);
}
