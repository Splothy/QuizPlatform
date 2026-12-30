namespace Domain.Administration;

public enum ProposalStatus { Pending, Approved, Merged, Rejected }

public sealed class CategoryProposal
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid AuthorId { get; init; }
    public required DateTime CreatedAt { get; init; }
    public required string Name { get; init; }
    public required string NormalizedName { get; init; }
    public ProposalStatus Status { get; private set; }
    public Guid? CategoryId { get; private set; }
    public string? Reason { get; private set; }
    public DateTime? ReviewedAt { get; private set; }

    public void Decide(ProposalStatus decision, Guid? categoryId, string? reason, DateTime now)
    {
        Status = decision;
        CategoryId = categoryId;
        Reason = reason?.Trim();
        ReviewedAt = now;
    }
}
