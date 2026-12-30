using Domain.Accounts;

namespace Infrastructure.Identity;

public sealed class EmailChallenge
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid? AccountId { get; init; }
    public required string Email { get; init; }
    public required string NormalizedEmail { get; init; }
    public required string Purpose { get; init; }
    public required string ProtectedCode { get; set; }
    public required DateTime CreatedAt { get; init; }
    public DateTime ExpiresAt { get; init; }
    public int Failures { get; set; }
    public string? FirstName { get; init; }
    public string? LastName { get; init; }
    public string? Nickname { get; init; }
    public ProfileType? ProfileType { get; init; }
    public string? PasswordHash { get; set; }
    public string? SecurityStamp { get; init; }
    public string? ContinuationHash { get; set; }
}
