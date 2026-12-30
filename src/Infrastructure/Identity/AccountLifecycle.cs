using Application.Administration;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Identity;

// The caller owns the account row lock and transaction, for both administrator and self-service actions.
public sealed class AccountLifecycle(ApplicationDbContext db, SessionStore sessions, TimeProvider clock)
{
    public async Task<bool> InProgressAsync(Guid id, CancellationToken token)
        => await db.LiveRooms.AnyAsync(r => r.EndedAt == null && r.Position >= 0 &&
               (r.HostId == id || db.LiveSeats.Any(s => s.RunId == r.Id && s.PlayerId == id && !s.Removed)), token)
           || await db.Attempts.AnyAsync(a => a.FinishedAt == null && a.PlayerId == id, token);

    public async Task DeleteAsync(Account user, CancellationToken token)
    {
        if (await InProgressAsync(user.Id, token))
            throw AdminException.Conflict("Finish the active attempt before deleting the account.");
        var now = clock.GetUtcNow().UtcDateTime;
        user.DeletedAt = now;
        await db.Quizzes.Where(q => q.OwnerId == user.Id && q.DeletedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(q => q.DeletedAt, now)
                .SetProperty(q => q.DeletedWithOwner, true)
                .SetProperty(q => q.ReviewRequestedAt, (DateTime?)null), token);
    }

    public async Task RestoreAsync(Account user, CancellationToken token)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (user.DeletedAt == null || user.DeletedAt <= now.AddDays(-30))
            throw AdminException.Conflict("Account cannot be restored.");
        user.DeletedAt = null;
        await db.Quizzes.Where(q => q.OwnerId == user.Id && q.DeletedWithOwner && q.DeletedAt > now.AddDays(-1))
            .ExecuteUpdateAsync(set => set.SetProperty(q => q.DeletedAt, (DateTime?)null)
                .SetProperty(q => q.DeletedWithOwner, false), token);
    }

    public async Task RevokeAsync(Guid id, CancellationToken token)
    {
        await sessions.RevokeAllAsync(id, token);
        var now = clock.GetUtcNow().UtcDateTime;
        await db.LiveRooms.Where(r => r.EndedAt == null && r.Position < 0 &&
                (r.HostId == id || db.LiveSeats.Any(s => s.RunId == r.Id && s.PlayerId == id)))
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.NextCheck, now), token);
    }
}
