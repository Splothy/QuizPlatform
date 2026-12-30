namespace Infrastructure.Persistence;

// One cumulative snapshot per process and UTC day. Id identifies a batch, never a visitor.
public sealed record TechnicalStatistic
{
    public Guid Id { get; init; }
    public DateOnly Day { get; init; }
    public long Requests { get; set; }
    public long ClientErrors { get; set; }
    public long ServerErrors { get; set; }
    public double TotalMilliseconds { get; set; }
    public double MaxMilliseconds { get; set; }
    public long Emails { get; set; }
    public DateTime? CleanupAt { get; set; }
    public string? CleanupMode { get; set; }
    public int Processed { get; set; }
    public bool Deferred { get; set; }
    public long CleanupMilliseconds { get; set; }
}
