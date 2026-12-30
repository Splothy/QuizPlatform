namespace Infrastructure.Persistence;

// A single expiring claim shared by API instances, including during a rolling restart.
internal sealed class CleanupLease
{
    public int Id { get; init; }
    public Guid? Owner { get; set; }
    public DateTime? Until { get; set; }
}
