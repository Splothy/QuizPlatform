using System.Net.Mail;
using Application.Accounts;
using Application.Accounts.Commands;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using static Application.Accounts.AccountStatus;

namespace Infrastructure.Identity;

public sealed partial class AccountManagement
{
    private const string ChangeEmail = "email-change";

    public async Task<AccountResult> RequestAsync(RequestEmailChange input, CancellationToken token)
    {
        var email = input.NewEmail.Trim();
        if (!MailAddress.TryCreate(email, out var address) || address.Address != email) return new(Invalid);
        var normalized = users.NormalizeEmail(email)!;
        var oldCode = EmailCodes.Generate();
        string newCode;
        do { newCode = EmailCodes.Generate(); } while (oldCode == newCode);
        EmailChallenge challenge;
        string oldEmail;
        await using (var tx = await db.Database.BeginTransactionAsync(token))
        {
            var user = await LockAsync(actor.Id, input.SessionId, token);
            if (user == null) return new(Unauthorized);
            oldEmail = user.Email!;
            var pending = db.EmailChallenges.Where(c => c.Purpose == ChangeEmail &&
                (c.AccountId == user.Id || c.NormalizedEmail == normalized));
            if (await pending.AnyAsync(c => c.CreatedAt > Now.AddMinutes(-1) ||
                    c.AccountId != user.Id && c.ExpiresAt > Now, token)) return new(RetryLater);
            if (!await VerifyAsync(user, input.Proof))
            {
                await tx.CommitAsync(token);
                return new(Unauthorized);
            }
            if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized, token)) return new(Conflict);
            var now = Now;
            challenge = new EmailChallenge
            {
                AccountId = user.Id, SecurityStamp = user.SecurityStamp, Purpose = ChangeEmail,
                Email = email, NormalizedEmail = normalized, CreatedAt = now, ExpiresAt = now.AddMinutes(10),
                ProtectedCode = ""
            };
            codes.Protect(challenge, $"{input.SessionId:N}/{oldCode}/{newCode}");
            await pending.ExecuteDeleteAsync(token);
            db.EmailChallenges.Add(challenge);
            try
            {
                await db.SaveChangesAsync(token);
                await tx.CommitAsync(token);
            }
            catch (DbUpdateException e) when (AccountRegistration.IsDuplicate(e)) { return new(RetryLater); }
        }

        // Do not hold database locks while waiting for Gmail.
        try
        {
            await mail.SendChangeCodeAsync(oldEmail, oldCode, true, token);
            await mail.SendChangeCodeAsync(email, newCode, false, token);
            return new(Sent, challenge.Id);
        }
        catch (Exception e) when (AccountRegistration.IsMailFailure(e, token) || e is OperationCanceledException)
        {
            await db.EmailChallenges.Where(c => c.Id == challenge.Id).ExecuteDeleteAsync(CancellationToken.None);
            token.ThrowIfCancellationRequested();
            logger.LogWarning("Email change code delivery failed ({Error}).", e.GetType().Name);
            return new(MailUnavailable);
        }
    }

    public async Task<AccountResult> ConfirmAsync(ConfirmEmailChange input, CancellationToken token)
    {
        string previous;
        await using (var tx = await db.Database.BeginTransactionAsync(token))
        {
            var user = await LockAsync(actor.Id, input.SessionId, token);
            if (user == null) return new(Unauthorized);
            var challenge = await codes.ReadLockedAsync(input.RequestId, ChangeEmail, token);
            if (challenge == null || challenge.AccountId != user.Id ||
                challenge.SecurityStamp != user.SecurityStamp) return new(Invalid);
            if (!codes.Matches(challenge, $"{input.SessionId:N}/{input.OldCode}/{input.NewCode}"))
            {
                challenge.Failures++;
                await db.SaveChangesAsync(token);
                await tx.CommitAsync(token);
                return new(Invalid);
            }
            if (await db.Users.AnyAsync(u => u.NormalizedEmail == challenge.NormalizedEmail, token))
                return new(Conflict);
            previous = user.Email!;
            user.Email = challenge.Email;
            user.EmailConfirmed = true;
            db.EmailChallenges.Remove(challenge);
            try
            {
                // Identity updates NormalizedEmail and the stamp in the same write. Google stays bound to its sub.
                if (!(await users.UpdateSecurityStampAsync(user)).Succeeded) return new(Conflict);
                await sessions.RevokeAllAsync(user.Id, token);
                await tx.CommitAsync(token);
            }
            catch (DbUpdateException e) when (AccountRegistration.IsDuplicate(e)) { return new(Conflict); }
        }

        try { await mail.NotifyEmailChangedAsync(previous, token); }
        catch (Exception e) when (AccountRegistration.IsMailFailure(e, token))
        {
            logger.LogWarning("Email change notification failed ({Error}).", e.GetType().Name);
        }
        return new(Completed);
    }
}
