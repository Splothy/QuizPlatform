namespace Domain.Administration;

public sealed class UserNotice
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Quizzes.QuizId? QuizId { get; init; }
    public Guid AccountId { get; init; }
    public required string Message { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? ReadAt { get; private set; }
    public DateTime ExpiresAt { get; private set; }

    public static UserNotice New(Guid recipient, string message, DateTime now, Quizzes.QuizId? quiz = null)
        => new() { QuizId = quiz, AccountId = recipient, Message = message, CreatedAt = now, ExpiresAt = now.AddDays(30) };
}
