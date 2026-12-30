using Application.Accounts;
using Domain.Accounts;
using Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Identity;

public sealed class SessionStore(ApplicationDbContext db, UserManager<Account> users,
    IUserStore<Account> store, TimeProvider clock, IDataProtectionProvider protection) : ISessionStore
{
    private const string Provider = "QuizPlatform";
    private const string Enrollment = "EnrollmentSession";
    private const string UsedCodes = "UsedAuthenticatorCodes";
    private readonly IDataProtector replay = protection.CreateProtector("QuizPlatform.Authenticator.v1");

    public async Task<SessionInfo?> LoginAsync(string email, string password, CancellationToken token)
    {
        var user = await users.FindByEmailAsync(email.Trim());
        if (user == null || !await users.HasPasswordAsync(user) || await users.IsLockedOutAsync(user))
            return null;

        if (!await users.CheckPasswordAsync(user, password))
        {
            await FailedAsync(user);
            return null;
        }

        var info = await StartAsync(user, token);
        if (info == null) return null;
        if (!info.Session.Pending) await users.ResetAccessFailedCountAsync(user);
        return info;
    }

    public async Task<(bool HasPassword, bool GoogleLinked)> MethodsAsync(Guid id, CancellationToken token)
    {
        var user = await UserAsync(id, token);
        return (await users.HasPasswordAsync(user),
            (await users.GetLoginsAsync(user)).Any(l => l.LoginProvider == GoogleAccounts.Provider));
    }

    // Reuse the account tracked during cookie validation. Only safe fields leave Identity.
    private async Task<Account> UserAsync(Guid id, CancellationToken token = default)
        => await db.Users.FindAsync([id], token) ?? throw new InvalidOperationException("Session account missing.");

    private static SessionInfo Describe(AccountSession session, Account user, string role, bool maintenance = false)
        => new(new(session.Id, session.Pending, session.ExpiresAt),
            new(user.Id, user.Email, user.FirstName, user.LastName, user.Nickname, user.ProfileType, user.TwoFactorEnabled, user.Avatar),
            role, maintenance);

    public async Task FailedAsync(Account user)
    {
        var settings = await db.PlatformSettings.AsNoTracking()
            .Select(s => new { s.LoginAttempts, s.LockoutMinutes }).SingleAsync();
        // A single atomic increment also counts simultaneous failures from different requests.
        var now = clock.GetUtcNow();
        var until = now.AddMinutes(settings.LockoutMinutes);
        var stamp = Guid.NewGuid().ToString();
        await db.Users.Where(u => u.Id == user.Id && u.LockoutEnabled && !(u.LockoutEnd > now))
            .ExecuteUpdateAsync(set => set
                .SetProperty(u => u.LockoutEnd, u => u.AccessFailedCount + 1 >= settings.LoginAttempts ? until : u.LockoutEnd)
                .SetProperty(u => u.AccessFailedCount, u => u.AccessFailedCount + 1 >= settings.LoginAttempts
                    ? 0 : u.AccessFailedCount + 1)
                .SetProperty(u => u.ConcurrencyStamp, stamp));
    }

    public static bool Available(Account account, DateTime now)
        => account.EmailConfirmed && account.DeletedAt == null && !(account.BlockedUntil > now);

    public async Task<SessionInfo?> GetAsync(Guid id, CancellationToken token)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var result = await (from s in db.Sessions
                            join u in db.Users on s.AccountId equals u.Id
                            join link in db.UserRoles on u.Id equals link.UserId
                            join role in db.Roles on link.RoleId equals role.Id
                            from settings in db.PlatformSettings
                            where s.Id == id && s.ExpiresAt > now && s.SecurityStamp == u.SecurityStamp
                            select new { Session = s, Account = u, Role = role.Name!, settings.Maintenance }).SingleOrDefaultAsync(token);

        if (result == null || !Available(result.Account, now)) return null;
        if (!result.Session.Pending && result.Role != AccountRoles.User && !result.Account.TwoFactorEnabled)
            return null;
        return Describe(result.Session, result.Account, result.Role, result.Maintenance);
    }

    public async Task<SessionInfo?> StartAsync(Account user, CancellationToken token)
    {
        if (!Available(user, clock.GetUtcNow().UtcDateTime) || await users.IsLockedOutAsync(user)) return null;
        var role = (await users.GetRolesAsync(user)).SingleOrDefault();
        if (role == null) return null;
        return await IssueAsync(user, role, user.TwoFactorEnabled || role != AccountRoles.User, token);
    }

    private async Task<SessionInfo> IssueAsync(Account user, string role, bool pending, CancellationToken token)
    {
        var session = new AccountSession
        {
            AccountId = user.Id,
            SecurityStamp = user.SecurityStamp!,
            Pending = pending,
            ExpiresAt = clock.GetUtcNow().UtcDateTime.Add(pending ? TimeSpan.FromMinutes(5) : TimeSpan.FromDays(7))
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync(token);
        return Describe(session, user, role);
    }

    internal async Task<bool> VerifyFactorAsync(Account user, string code, bool recovery)
        => recovery
            ? (await users.RedeemTwoFactorRecoveryCodeAsync(user, code)).Succeeded
            : await AcceptAuthenticatorCodeAsync(user, code);

    public async Task<SessionInfo?> CompleteAsync(SessionInfo current, string code, bool recovery,
        CancellationToken token)
    {
        var user = await UserAsync(current.Account.Id, token);
        if (!current.Session.Pending || !user.TwoFactorEnabled || await users.IsLockedOutAsync(user))
            return null;
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        if (!await VerifyFactorAsync(user, code, recovery))
        {
            await FailedAsync(user);
            await transaction.CommitAsync(token);
            return null;
        }

        if (!await ConsumeAsync(current.Session.Id, token)) return null;
        if (!(await users.ResetAccessFailedCountAsync(user)).Succeeded) return null;
        var session = await IssueAsync(user, current.Role, false, token);
        await transaction.CommitAsync(token);
        return session;
    }

    public async Task<string?> SetupAsync(SessionInfo current)
    {
        var user = await UserAsync(current.Account.Id);
        if (user.TwoFactorEnabled || await users.IsLockedOutAsync(user)) return null;

        if (await IsEnrollingAsync(current, user)) return await users.GetAuthenticatorKeyAsync(user);
        // Create the seed without changing the security stamp of the enrollment session.
        var newKey = users.GenerateNewAuthenticatorKey();
        await ((IUserAuthenticatorKeyStore<Account>)store).SetAuthenticatorKeyAsync(
            user, newKey, CancellationToken.None);
        var saved = await users.SetAuthenticationTokenAsync(user, Provider, Enrollment, current.Session.Id.ToString());
        return saved.Succeeded ? newKey : null;
    }

    public async Task<(SessionInfo Session, string[] Codes)?> EnableAsync(SessionInfo current,
        string code, CancellationToken token)
    {
        var user = await UserAsync(current.Account.Id, token);
        if (user.TwoFactorEnabled || await users.IsLockedOutAsync(user) || !await IsEnrollingAsync(current, user))
            return null;
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        if (!await AcceptAuthenticatorCodeAsync(user, code))
        {
            await FailedAsync(user);
            await transaction.CommitAsync(token);
            return null;
        }

        if (!await ConsumeAsync(current.Session.Id, token)) return null;
        if (!(await users.RemoveAuthenticationTokenAsync(user, Provider, Enrollment)).Succeeded) return null;
        if (!(await users.SetTwoFactorEnabledAsync(user, true)).Succeeded) return null;
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);
        if (codes == null) return null;
        await RevokeAllAsync(user.Id, token);
        var session = await IssueAsync(user, current.Role, false, token);
        await transaction.CommitAsync(token);
        return (session, codes.ToArray());
    }

    private async Task<bool> IsEnrollingAsync(SessionInfo current, Account user)
        => await users.GetAuthenticationTokenAsync(user, Provider, Enrollment)
           == current.Session.Id.ToString();

    private sealed record UsedCode(string Code, DateTime ExpiresAt);

    private async Task<bool> AcceptAuthenticatorCodeAsync(Account user, string code)
    {
        if (code.Length != 6 || code.Any(c => !char.IsAsciiDigit(c)) ||
            !await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, code))
            return false;

        // Identity accepts adjacent time steps. Keep one bounded, protected replay window per account.
        var previous = await users.GetAuthenticationTokenAsync(user, Provider, UsedCodes);
        List<UsedCode> recent = [];
        if (previous != null)
        {
            try
            {
                recent = JsonSerializer.Deserialize<List<UsedCode>>(replay.Unprotect(previous))!;
            }
            catch (CryptographicException) { return false; }
        }

        var now = clock.GetUtcNow().UtcDateTime;
        recent.RemoveAll(entry => entry.ExpiresAt <= now);
        if (recent.Any(entry => entry.Code == code)) return false;
        recent.Add(new(code, now.AddMinutes(3)));
        return (await users.SetAuthenticationTokenAsync(user, Provider, UsedCodes,
            replay.Protect(JsonSerializer.Serialize(recent)))).Succeeded;
    }

    public async Task<bool> DisableAsync(SessionInfo current, string code, bool recovery, CancellationToken token)
    {
        var user = await UserAsync(current.Account.Id, token);
        if (current.Role != AccountRoles.User || !user.TwoFactorEnabled || await users.IsLockedOutAsync(user))
            return false;

        await using var transaction = await db.Database.BeginTransactionAsync(token);
        if (!await VerifyFactorAsync(user, code, recovery))
        {
            await FailedAsync(user);
            await transaction.CommitAsync(token);
            return false;
        }

        if (!(await users.SetTwoFactorEnabledAsync(user, false)).Succeeded ||
            !(await users.ResetAuthenticatorKeyAsync(user)).Succeeded ||
            await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 0) == null) return false;
        await RevokeAllAsync(user.Id, token);
        await transaction.CommitAsync(token);
        return true;
    }

    public async Task<bool> ConsumeAsync(Guid id, CancellationToken token)
        => await db.Sessions.Where(s => s.Id == id).ExecuteDeleteAsync(token) == 1;

    public Task RevokeAllAsync(Guid accountId, CancellationToken token)
        => db.Sessions.Where(s => s.AccountId == accountId).ExecuteDeleteAsync(token);
}
