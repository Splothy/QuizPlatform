using System.Text.Json;
using Application.Administration;
using Application.Common.Interfaces.Services;
using Domain.Accounts;
using Infrastructure.Identity;
using Infrastructure.Persistence;
using Infrastructure.Persistence.Configurations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Administration;

public sealed class UserAdministration(ApplicationDbContext db, UserManager<Account> users, ICurrentAccount actor,
    AccountLifecycle lifecycle, AdminAudit audit, TimeProvider clock, Live.LiveSignal live) : IUserAdministration
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private async Task ChangeAsync(Guid id, string action, Func<Account, Task> change,
        CancellationToken token, string? details = null, bool restore = false, bool revoke = false)
    {
        if (!actor.IsAdministrator || id == AccountsConfiguration.OwnerId || actor.Id == id)
            throw AdminException.Forbidden();

        await using var transaction = db.Database.CurrentTransaction == null
            ? await db.Database.BeginTransactionAsync(token) : null;
        var user = await db.Users.FromSqlInterpolated($"""SELECT * FROM "AspNetUsers" WHERE id = {id} FOR UPDATE""")
            .SingleOrDefaultAsync(token) ?? throw AdminException.Missing();
        if (!actor.IsSuperAdmin && !await users.IsInRoleAsync(user, AccountRoles.User))
            throw AdminException.Forbidden();
        if ((user.DeletedAt != null) != restore || user.DeletedAt <= Now.AddDays(-30))
            throw AdminException.Conflict("Account is not available for this operation.");

        await change(user);
        audit.Record(action, id, details);
        try
        {
            var result = revoke ? await users.UpdateSecurityStampAsync(user) : await users.UpdateAsync(user);
            if (!result.Succeeded) throw AdminException.Conflict("Account could not be updated.");
            if (revoke) await lifecycle.RevokeAsync(id, token);
            if (transaction != null) await transaction.CommitAsync(token);
            if (revoke) live.Wake();
        }
        catch (DbUpdateException e) when (AccountRegistration.IsDuplicate(e))
        {
            throw AdminException.Conflict("Nickname is already in use.");
        }
    }

    public Task EditAsync(Guid id, ProfileInput input, CancellationToken token)
        => ChangeAsync(id, "user.edit", user =>
        {
            if (!Enum.TryParse<ProfileType>(input.ProfileType, true, out var type) || !Enum.IsDefined(type))
                throw AdminException.Invalid("Unknown profile type.");
            user.UpdateProfile(input.FirstName, input.LastName, input.Nickname, type);
            return Task.CompletedTask;
        }, token, input.ProfileType);

    public Task BlockAsync(Guid id, BlockInput input, CancellationToken token)
    {
        var now = Now;
        if ((input.Days.HasValue ? 1 : 0) + (input.Until.HasValue ? 1 : 0) + (input.Permanent ? 1 : 0) != 1 ||
            input.Days is not (null or 1 or 3 or 7 or 14 or 30) || input.Until?.UtcDateTime <= now)
            throw AdminException.Invalid("Choose one valid block duration.");
        var until = input.Permanent ? DateTime.MaxValue : input.Until?.UtcDateTime ?? now.AddDays(input.Days!.Value);
        return ChangeAsync(id, "user.block", user =>
        {
            user.BlockedUntil = until;
            user.BlockQuizzes = input.IncludeQuizzes;
            return Task.CompletedTask;
        }, token, JsonSerializer.Serialize(new { input.Reason, input.IncludeQuizzes, input.Permanent, until }), revoke: true);
    }

    public Task UnblockAsync(Guid id, CancellationToken token)
        => ChangeAsync(id, "user.unblock", user =>
        {
            if (!(user.BlockedUntil > Now)) throw AdminException.Conflict("Account is not blocked.");
            user.BlockedUntil = null;
            user.BlockQuizzes = false;
            return Task.CompletedTask;
        }, token);

    public Task DeleteAsync(Guid id, CancellationToken token)
        => ChangeAsync(id, "user.delete", user => lifecycle.DeleteAsync(user, token), token, revoke: true);

    public Task RestoreAsync(Guid id, CancellationToken token)
        => ChangeAsync(id, "user.restore", user => lifecycle.RestoreAsync(user, token), token, restore: true);

    public Task LimitsAsync(Guid id, Limits limits, CancellationToken token)
        => ChangeAsync(id, "user.limits", async user =>
        {
            var settings = await db.PlatformSettings.FromSqlRaw("SELECT * FROM platform_settings FOR SHARE")
                .AsNoTracking().SingleAsync(token);
            if (!actor.IsSuperAdmin && (limits.QuizLimit > settings.MaxAdminQuizzes ||
                limits.QuestionLimit > settings.MaxAdminQuestions || limits.StorageMb > settings.MaxAdminStorageMb ||
                limits.PlayerLimit > settings.MaxAdminPlayers)) throw AdminException.Forbidden();
            user.QuizLimit = limits.QuizLimit;
            user.QuestionLimit = limits.QuestionLimit;
            user.StorageMb = limits.StorageMb;
            user.PlayerLimit = limits.PlayerLimit;
        }, token, JsonSerializer.Serialize(limits));
}
