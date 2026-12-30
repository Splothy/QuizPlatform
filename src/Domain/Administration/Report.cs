using Domain.Quizzes;

namespace Domain.Administration;

public sealed class Report
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid AuthorId { get; init; }
    public QuizId? QuizId { get; init; }
    public Guid? UserId { get; init; }
    public required string Reason { get; init; }
    public string? Comment { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? ClosedAt { get; set; }
    public string? Decision { get; set; }
}
