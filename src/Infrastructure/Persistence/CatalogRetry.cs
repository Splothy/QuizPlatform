namespace Infrastructure.Persistence;

// A newer, lower score can become the weekly best once the all-time record expires.
// The participant row already holds each new record, which outlives all earlier scores.
public sealed record CatalogRetry(long FinishOrder, Guid ParticipantId, DateTime FinishedAt,
    long Points, long DurationTicks)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
}
