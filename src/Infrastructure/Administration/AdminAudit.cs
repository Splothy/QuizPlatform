using Application.Common.Interfaces.Services;
using Domain.Administration;
using Infrastructure.Persistence;

namespace Infrastructure.Administration;

// Added to the same DbContext and committed with the action that produced it.
public sealed class AdminAudit(ApplicationDbContext db, ICurrentAccount actor, TimeProvider clock)
{
    public void Record(string action, Guid? target = null, string? details = null)
    {
        if (!actor.IsAdministrator) return;
        db.AuditEntries.Add(new AuditEntry
        {
            ActorId = actor.Id, CreatedAt = clock.GetUtcNow().UtcDateTime,
            Action = action, TargetId = target, Details = details
        });
    }
}
