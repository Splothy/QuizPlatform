using Application.Accounts;
using Domain.Accounts;
using Infrastructure.Persistence;
using Infrastructure.Administration;
using Application.Common.Interfaces.Services;
using Infrastructure.Persistence.Configurations;
using Microsoft.AspNetCore.Identity;

namespace Infrastructure.Identity;

public sealed class AccountAccess(ApplicationDbContext db, UserManager<Account> users, SessionStore sessions,
    AdminAudit audit, ICurrentAccount actor) : IAccountAccess
{
    public async Task<string?> GetRoleAsync(Guid id)
    {
        var user = await users.FindByIdAsync(id.ToString());
        return user == null ? null : (await users.GetRolesAsync(user)).SingleOrDefault();
    }

    public async Task<bool> SetRoleAsync(Guid id, string role, CancellationToken token)
    {
        if (!actor.IsSuperAdmin || id == AccountsConfiguration.OwnerId || role is not (AccountRoles.User or AccountRoles.Admin))
            return false;

        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var user = await users.FindByIdAsync(id.ToString());
        if (user == null || user.DeletedAt != null || !user.EmailConfirmed) return false;
        var previous = (await users.GetRolesAsync(user)).SingleOrDefault();
        if (previous == role) return true;
        if (previous is not (AccountRoles.User or AccountRoles.Admin)) return false;
        audit.Record("user.role", id, $"{previous} -> {role}");
        if (!(await users.RemoveFromRoleAsync(user, previous)).Succeeded ||
            !(await users.AddToRoleAsync(user, role)).Succeeded ||
            !(await users.UpdateSecurityStampAsync(user)).Succeeded) return false;

        await sessions.RevokeAllAsync(id, token);
        await transaction.CommitAsync(token);
        return true;
    }
}
