namespace Infrastructure.Identity;

public sealed class AccountSession
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid AccountId { get; init; }
    public required string SecurityStamp { get; init; }
    public required DateTime ExpiresAt { get; init; }
    public bool Pending { get; init; }
}
