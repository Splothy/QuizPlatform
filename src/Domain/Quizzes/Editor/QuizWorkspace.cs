namespace Domain.Quizzes.Editor;

public sealed class QuizWorkspace
{
    public required QuizId QuizId { get; init; }
    public long Revision { get; set; } = 1;
    // Null when the saved draft is identical to the latest publication.
    // Only set when the legacy unique title differs from the author's title.
    public string? DisplayTitle { get; set; }
    public string? Draft { get; set; }
    public int QuestionCount { get; set; }
    public string? QuestionTypes { get; set; }
    public Guid? PublishedId { get; set; }
    public QuizId? SourceId { get; init; }
    public string? SourceTitle { get; init; }
    public string? SourceAuthor { get; init; }
    public bool NeedsModeration { get; set; }
}

public sealed class QuizVersion
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required QuizId QuizId { get; init; }
    public required int Variant { get; init; }
    public required long Revision { get; init; }
    public required DateTime PublishedAt { get; init; }
    public required string Visibility { get; init; }
    public bool AllowCopy { get; init; }
    public required Guid[] CategoryIds { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public int QuestionCount { get; init; }
    public long MaxPoints { get; init; }
    public long? DurationSeconds { get; set; }
    public Guid? CoverId { get; init; }
    public string? Payload { get; set; }
    public bool Retained { get; set; }
}
