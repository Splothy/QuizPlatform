using System.Collections.Concurrent;
using Application.Common.Interfaces.Services;
using Domain.Quizzes;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Tests.Common;

public sealed record TestQuizCreatedNotification(QuizId Id, string Title, bool WasPersisted);

public sealed class TestNotificationService(IServiceScopeFactory scopeFactory) : INotificationService
{
    private readonly ConcurrentQueue<TestQuizCreatedNotification> notifications = new();

    public IReadOnlyList<TestQuizCreatedNotification> Notifications => notifications.ToArray();

    public void Reset() => notifications.Clear();

    public async Task NotifyQuizCreatedAsync(QuizId id, string title, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var wasPersisted = await database.Quizzes.AnyAsync(quiz => quiz.Id == id, cancellationToken);
        notifications.Enqueue(new TestQuizCreatedNotification(id, title, wasPersisted));
    }
}
