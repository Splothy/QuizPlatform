using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Application.Accounts;
using Application.Accounts.Commands;
using Domain.Accounts;
using Infrastructure.Administration;
using Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using static Application.Accounts.AccountStatus;

namespace Infrastructure.Identity;

public sealed class AccountRegistration(
    ApplicationDbContext db, UserManager<Account> users, IAccountEmail mail,
    EmailCodes codes, TimeProvider clock, ILogger<AccountRegistration> logger, AdminAudit audit) : IAccountRegistration
{
    private const string Register = "register";
    private const string Reset = "reset";
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public Task<AccountResult> RegisterAsync(RegisterAccountCommand request, CancellationToken token)
        => BeginAsync(request.Email, request.FirstName, request.LastName, request.Nickname,
            request.ProfileType, request.Password, token);

    public Task<AccountResult> InviteAsync(InviteInput input, CancellationToken token)
        => BeginAsync(input.Email, input.Profile.FirstName, input.Profile.LastName,
            input.Profile.Nickname, input.Profile.ProfileType, null, token);

    private async Task<AccountResult> BeginAsync(string addressInput, string firstName, string lastName,
        string nickname, string profileType, string? password, CancellationToken token)
    {
        if (!Enum.TryParse<ProfileType>(profileType, true, out var type) || !Enum.IsDefined(type)) return new(Invalid);
        var email = addressInput.Trim();
        if (!MailAddress.TryCreate(email, out var address) || address.Address != email)
            return new(Invalid);
        var normalized = users.NormalizeEmail(email)!;
        if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized, token)) return new(Conflict);
        if (!await PrepareCodeAsync(normalized, Register, token)) return new(RetryLater);

        // Only hash a password once the address is eligible for a new code.
        var user = Account.Create(Guid.NewGuid(), email, firstName, lastName, nickname, type);
        var challenge = new EmailChallenge
        {
            Purpose = Register, Email = email, NormalizedEmail = normalized,
            FirstName = user.FirstName, LastName = user.LastName, Nickname = user.Nickname,
            ProfileType = user.ProfileType, PasswordHash = password == null ? null : users.PasswordHasher.HashPassword(user, password),
            CreatedAt = Now, ExpiresAt = Now.AddMinutes(15), ProtectedCode = ""
        };
        if (password == null) audit.Record("user.invite", challenge.Id);
        return await SendAsync(challenge, token);
    }

    public async Task<AccountResult> ForgotAsync(string email, CancellationToken token)
    {
        // A Google-only account cannot acquire a password through the reset flow.
        var normalized = users.NormalizeEmail(email.Trim())!;
        var user = await db.Users.Where(u => u.NormalizedEmail == normalized && u.PasswordHash != null &&
                u.DeletedAt == null && u.EmailConfirmed)
            .Select(u => new { u.Id, u.Email, u.NormalizedEmail, u.SecurityStamp }).SingleOrDefaultAsync(token);
        if (user == null || !await PrepareCodeAsync(normalized, Reset, token))
            return new(Sent, Guid.NewGuid());

        var challenge = new EmailChallenge
        {
            AccountId = user.Id, Purpose = Reset, Email = user.Email!, NormalizedEmail = user.NormalizedEmail!,
            CreatedAt = Now, ExpiresAt = Now.AddMinutes(10), ProtectedCode = "",
            SecurityStamp = user.SecurityStamp
        };
        var result = await SendAsync(challenge, token);
        return result.Status == Sent ? result : new(Sent, Guid.NewGuid());
    }

    private async Task<bool> PrepareCodeAsync(string email, string purpose, CancellationToken token)
    {
        var previous = await db.EmailChallenges.SingleOrDefaultAsync(c =>
            c.NormalizedEmail == email && c.Purpose == purpose, token);
        if (previous == null) return true;
        if (previous.CreatedAt > Now.AddSeconds(-60)) return false;
        // Delete only the challenge we observed, in the same SaveChanges as its replacement.
        db.EmailChallenges.Remove(previous);
        return true;
    }

    private async Task<AccountResult> SendAsync(EmailChallenge challenge, CancellationToken token)
    {
        var code = EmailCodes.Generate();
        codes.Protect(challenge, code);
        db.EmailChallenges.Add(challenge);
        try
        {
            await db.SaveChangesAsync(token);
        }
        catch (DbUpdateException e) when (e is DbUpdateConcurrencyException || IsDuplicate(e))
        {
            // Another request already inserted or replaced this address/purpose pair.
            return new(RetryLater);
        }

        try
        {
            if (challenge.Purpose == Register && challenge.PasswordHash == null)
                await mail.SendInvitationAsync(challenge.Email, challenge.Id, code, token);
            else
                await mail.SendAsync(challenge.Email, code, challenge.Purpose == Reset, token);
            return new(Sent, challenge.Id);
        }
        catch (Exception e) when (IsMailFailure(e, token) || e is OperationCanceledException)
        {
            await db.EmailChallenges.Where(c => c.Id == challenge.Id).ExecuteDeleteAsync(CancellationToken.None);
            token.ThrowIfCancellationRequested();
            logger.LogWarning("Email code delivery failed ({Error}).", e.GetType().Name);
            return new(MailUnavailable);
        }
    }

    private bool ValidCode(EmailChallenge challenge, string? code)
        => code?.Length == 6 && codes.Matches(challenge, code);

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public async Task<AccountResult> VerifyAsync(VerifyEmailCommand request, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var challenge = await codes.ReadLockedAsync(request.RequestId, Register, token);
        if (challenge == null) return new(Invalid);
        var continuing = request.Continuation is not null;
        if (continuing ? challenge.ContinuationHash != Hash(request.Continuation!)
            : !ValidCode(challenge, request.Code))
        {
            challenge.Failures++;
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return new(Invalid);
        }

        var nickname = continuing ? request.Nickname! : challenge.Nickname!;
        var user = Account.Create(Guid.NewGuid(), challenge.Email, challenge.FirstName!,
            challenge.LastName!, nickname, challenge.ProfileType!.Value);
        user.RegisteredAt = Now;
        // After a nickname conflict the invitation already has a password hash.
        var invited = challenge.PasswordHash == null || continuing &&
            await db.AuditEntries.AnyAsync(e => e.Action == "user.invite" && e.TargetId == challenge.Id, token);
        user.RegistrationMethod = invited ? "invitation" : "email";
        if (challenge.PasswordHash == null)
        {
            if (request.Password == null) return new(Invalid);
            challenge.PasswordHash = users.PasswordHasher.HashPassword(user, request.Password);
        }
        user.PasswordHash = challenge.PasswordHash;

        // Keep proof of email ownership across nickname conflicts, never just the request ID.
        await transaction.CreateSavepointAsync("before_user", token);
        try
        {
            if (!(await users.CreateAsync(user)).Succeeded) return new(Conflict);
            if (!(await users.AddToRoleAsync(user, AccountRoles.User)).Succeeded) return new(Invalid);
        }
        catch (DbUpdateException e) when (IsDuplicate(e))
        {
            if (e.InnerException is not PostgresException { ConstraintName: "ix_asp_net_users_normalized_nickname" })
                return new(Conflict);

            await transaction.RollbackToSavepointAsync("before_user", token);
            db.Entry(user).State = EntityState.Detached;
            var continuation = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            challenge.ProtectedCode = "";
            challenge.ContinuationHash = Hash(continuation);
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return new(Conflict, challenge.Id, continuation);
        }

        db.EmailChallenges.Remove(challenge);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return new(Completed);
    }

    public async Task<AccountResult> ResetAsync(Guid id, string code, string password, CancellationToken token)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var challenge = await codes.ReadLockedAsync(id, Reset, token);
        if (challenge == null) return new(Invalid);
        if (!ValidCode(challenge, code))
        {
            challenge.Failures++;
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return new(Invalid);
        }

        var user = await users.FindByIdAsync(challenge.AccountId.ToString()!);
        if (user == null || user.DeletedAt != null || user.SecurityStamp != challenge.SecurityStamp ||
            user.NormalizedEmail != challenge.NormalizedEmail) return new(Invalid);
        var resetToken = await users.GeneratePasswordResetTokenAsync(user);
        if (!(await users.ResetPasswordAsync(user, resetToken, password)).Succeeded) return new(Invalid);

        await db.Sessions.Where(s => s.AccountId == user.Id).ExecuteDeleteAsync(token);
        db.EmailChallenges.Remove(challenge);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        try
        {
            await mail.NotifyPasswordChangedAsync(user.Email!, token);
        }
        catch (Exception e) when (IsMailFailure(e, token))
        {
            // The password is already committed and the code must stay consumed.
            logger.LogWarning("Password change notification failed ({Error}).", e.GetType().Name);
        }
        return new(Completed);
    }

    internal static bool IsMailFailure(Exception error, CancellationToken token)
        => error is HttpRequestException or InvalidOperationException or FormatException or System.Text.Json.JsonException
            || error is OperationCanceledException && !token.IsCancellationRequested;

    public static bool IsDuplicate(DbUpdateException exception)
        => exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
