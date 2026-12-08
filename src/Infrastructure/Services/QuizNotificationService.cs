using Application.Common.Interfaces.Services;
using Domain.Quizzes;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Services;

public sealed class QuizNotificationService(ILogger<QuizNotificationService> logger) : INotificationService
{
    public Task NotifyQuizCreatedAsync(QuizId id, string title, CancellationToken cancellationToken)
    {
        logger.LogInformation("Quiz {QuizId} was created with title {QuizTitle}.", id.Value, title);
        return Task.CompletedTask;
    }
}
