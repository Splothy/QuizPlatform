using Application.Accounts;
using Application.Accounts.Commands;
using Application.Common.Interfaces.Services;
using Domain.Accounts;
using Infrastructure.Live;
using Infrastructure.Persistence;
using Infrastructure.Persistence.Configurations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using static Application.Accounts.AccountStatus;

namespace Infrastructure.Identity;

public sealed partial class AccountManagement(ApplicationDbContext db, UserManager<Account> users,
    ICurrentAccount actor, AccountLifecycle lifecycle, SessionStore sessions, LiveSignal live,
    TimeProvider clock, EmailCodes codes, IAccountEmail mail, ILogger<AccountManagement> logger) : IAccountManagement
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<string> SuggestAsync(string firstName, CancellationToken token)
    {
        var name = NicknameSuggestion.FromName(firstName);
        // Check candidates against the unique index, including accounts still in the trash.
        for (var start = 0; ; start = Random.Shared.Next(1000, 1000000))
        {
            var candidates = Enumerable.Range(start, 32).Select(i => i == 0 ? name : name + i).ToArray();
            var normalized = candidates.Select(Account.NormalizeNick).ToArray();
            var taken = await db.Users.Where(u => normalized.Contains(u.NormalizedNickname))
                .Select(u => u.NormalizedNickname).ToListAsync(token);
            var index = Array.FindIndex(normalized, n => !taken.Contains(n));
            if (index >= 0) return candidates[index];
        }
    }

    public async Task<DeletionPreview> PreviewAsync(CancellationToken token)
    {
        var id = actor.Id;
        var counts = await db.Quizzes.Where(q => q.OwnerId == id && !(q.DeletedAt <= Now.AddDays(-1)))
            .GroupBy(q => q.DeletedAt != null).Select(g => new { Trash = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Trash, x => x.Count, token);
        return new(id == AccountsConfiguration.OwnerId, await lifecycle.InProgressAsync(id, token),
            counts.GetValueOrDefault(false), counts.GetValueOrDefault(true));
    }

    public async Task<AccountResult> EditAsync(UpdateProfile input, CancellationToken token)
    {
        var user = await db.Users.SingleAsync(u => u.Id == actor.Id, token);
        user.UpdateProfile(input.FirstName, input.LastName, input.Nickname, Enum.Parse<ProfileType>(input.ProfileType, true));
        if (input.Avatar is { } avatar) user.Avatar = avatar;
        try
        {
            return new((await users.UpdateAsync(user)).Succeeded ? Completed : Conflict);
        }
        catch (DbUpdateException e) when (AccountRegistration.IsDuplicate(e)) { return new(Conflict); }
    }

    private async Task<Account?> LockAsync(Guid id, Guid? sessionId, CancellationToken token)
    {
        // Authentication may already have loaded the user before another request committed.
        if (db.Users.Local.FindEntry(id) is { } tracked) tracked.State = EntityState.Detached;
        var user = await db.Users.FromSqlInterpolated($"""SELECT * FROM "AspNetUsers" WHERE id = {id} FOR UPDATE""")
            .SingleOrDefaultAsync(token);
        if (user == null || !user.EmailConfirmed || user.BlockedUntil > Now) return null;
        if (sessionId == null) return user.DeletedAt > Now.AddDays(-30) ? user : null;
        if (user.DeletedAt != null || !await db.Sessions.AnyAsync(s => s.Id == sessionId && s.AccountId == id &&
            !s.Pending && s.SecurityStamp == user.SecurityStamp && s.ExpiresAt > Now, token)) return null;
        return user;
    }

    private async Task<bool> VerifyAsync(Account user, AccountProof proof)
    {
        if (await users.IsLockedOutAsync(user)) return false;
        var valid = proof.GoogleSubject != null
            ? (await users.GetLoginsAsync(user)).Any(l => l.LoginProvider == GoogleAccounts.Provider &&
                l.ProviderKey == proof.GoogleSubject)
            : proof.Password != null && await users.CheckPasswordAsync(user, proof.Password);
        if (valid && user.TwoFactorEnabled)
            valid = proof.Code != null && await sessions.VerifyFactorAsync(user, proof.Code, proof.Recovery);
        if (!valid)
        {
            await sessions.FailedAsync(user);
            return false;
        }
        return (await users.ResetAccessFailedCountAsync(user)).Succeeded;
    }

    public Task<AccountResult> DeleteAsync(DeleteMyAccount input, CancellationToken token)
        => ChangeStateAsync(actor.Id, input.SessionId, input.Proof, token);

    public async Task<AccountResult> RestoreAsync(RestoreMyAccount input, CancellationToken token)
    {
        var user = input.Proof.GoogleSubject is { } subject
            ? await users.FindByLoginAsync(GoogleAccounts.Provider, subject)
            : input.Email == null ? null : await users.FindByEmailAsync(input.Email.Trim());
        if (user == null || user.DeletedAt == null) return new(Unauthorized);
        return await ChangeStateAsync(user.Id, null, input.Proof, token);
    }

    private async Task<AccountResult> ChangeStateAsync(Guid id, Guid? sessionId, AccountProof proof, CancellationToken token)
    {
        if (id == AccountsConfiguration.OwnerId) return new(Forbidden);
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var user = await LockAsync(id, sessionId, token);
        if (user == null) return new(Unauthorized);
        if (!await VerifyAsync(user, proof))
        {
            await tx.CommitAsync(token);
            return new(Unauthorized);
        }
        if (sessionId == null) await lifecycle.RestoreAsync(user, token);
        else await lifecycle.DeleteAsync(user, token);
        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded) return new(Conflict);
        await lifecycle.RevokeAsync(id, token);
        await tx.CommitAsync(token);
        live.Wake();
        return new(Completed);
    }
}
