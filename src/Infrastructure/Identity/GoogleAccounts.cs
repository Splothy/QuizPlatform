using Application.Accounts;
using Domain.Accounts;
using Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Identity;

public sealed class GoogleAccounts(ApplicationDbContext db, UserManager<Account> users, SessionStore sessions,
    TimeProvider clock) : IGoogleAccounts
{
    public const string Provider = IGoogleAccounts.Provider;

    public async Task<Guid?> FindAsync(string subject) => (await users.FindByLoginAsync(Provider, subject))?.Id;

    public async Task<SessionInfo?> SignInAsync(Guid id, CancellationToken token)
        => await db.Users.FindAsync([id], token) is { } user ? await sessions.StartAsync(user, token) : null;

    public async Task<Guid?> CreateAsync(string subject, string email, string firstName,
        string lastName, string nickname, ProfileType type, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        if (!await db.PlatformSettings.AnyAsync(s => s.RegistrationEnabled && !s.Maintenance, token)) return null;
        var account = Account.Create(Guid.NewGuid(), email, firstName, lastName, nickname, type);
        account.RegisteredAt = clock.GetUtcNow().UtcDateTime;
        account.RegistrationMethod = "google";
        try
        {
            if (!(await users.CreateAsync(account)).Succeeded ||
                !(await users.AddToRoleAsync(account, AccountRoles.User)).Succeeded ||
                !(await users.AddLoginAsync(account, new UserLoginInfo(Provider, subject, Provider))).Succeeded)
                return null;

            await transaction.CommitAsync(token);
            return account.Id;
        }
        catch (DbUpdateException exception) when (AccountRegistration.IsDuplicate(exception))
        {
            return null;
        }
    }

    public async Task<bool> AddPasswordAsync(Guid id, string password, CancellationToken token)
    {
        if (await db.Users.FindAsync([id], token) is not { } user) return false;
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        if (await users.HasPasswordAsync(user) || !(await users.AddPasswordAsync(user, password)).Succeeded)
            return false;

        await sessions.RevokeAllAsync(user.Id, token);
        await transaction.CommitAsync(token);
        return true;
    }

    public async Task<bool> UnlinkAsync(Guid id, string password, CancellationToken token)
    {
        if (await db.Users.FindAsync([id], token) is not { } user) return false;
        if (!await users.HasPasswordAsync(user) || await users.IsLockedOutAsync(user)) return false;
        if (!await users.CheckPasswordAsync(user, password))
        {
            await sessions.FailedAsync(user);
            return false;
        }
        var login = (await users.GetLoginsAsync(user)).SingleOrDefault(item => item.LoginProvider == Provider);
        if (login == null) return false;

        await using var transaction = await db.Database.BeginTransactionAsync(token);
        if (!(await users.RemoveLoginAsync(user, Provider, login.ProviderKey)).Succeeded) return false;
        await sessions.RevokeAllAsync(user.Id, token);
        await transaction.CommitAsync(token);
        return true;
    }

    public async Task<bool> LinkAsync(Guid id, string subject, string email)
    {
        if (await db.Users.FindAsync([id]) is not { } user) return false;
        if (users.NormalizeEmail(email) != user.NormalizedEmail ||
            (await users.GetLoginsAsync(user)).Any(login => login.LoginProvider == Provider))
            return false;

        try
        {
            return (await users.AddLoginAsync(user, new UserLoginInfo(Provider, subject, Provider))).Succeeded;
        }
        catch (DbUpdateException exception) when (AccountRegistration.IsDuplicate(exception))
        {
            return false;
        }
    }
}
