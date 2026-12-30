namespace Domain.Quizzes.Editor;

public sealed class MediaAsset
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid OwnerId { get; init; }
    public required string ObjectKey { get; init; }
    public required string Hash { get; init; }
    public long SizeBytes { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? UnusedSince { get; set; }
    public bool Uploading { get; set; }
    public bool Deleting { get; set; }
    public DateTime? DeleteLeaseUntil { get; set; }
}

public sealed class MediaLink
{
    public required QuizId QuizId { get; init; }
    public required Guid AssetId { get; init; }
    // Draft uses the quiz ID. Published content uses its immutable publication ID.
    public required Guid DocumentId { get; init; }
}

public sealed class StorageUsage
{
    public int Id { get; init; }
    public long Reads { get; set; }
    public long Writes { get; set; }
}
