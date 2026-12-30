namespace Domain.Administration;

public sealed class AuditEntry
{
    public long Id { get; init; }
    public required Guid ActorId { get; init; }
    public required DateTime CreatedAt { get; init; }
    public required string Action { get; init; }
    public Guid? TargetId { get; init; }
    public string? Details { get; init; }
}
