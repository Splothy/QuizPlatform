using Application.Accounts.Commands;

namespace Application.Accounts;

public sealed record InviteInput([System.ComponentModel.DataAnnotations.EmailAddress,
    System.ComponentModel.DataAnnotations.MaxLength(254)] string Email, Administration.ProfileInput Profile);

public enum AccountStatus { Sent, Completed, Conflict, Invalid, RetryLater, MailUnavailable, Unauthorized, Forbidden }

public sealed record AccountResult(AccountStatus Status, Guid? RequestId = null, string? Continuation = null);

public interface IAccountRegistration
{
    Task<AccountResult> InviteAsync(InviteInput input, CancellationToken token);
    Task<AccountResult> RegisterAsync(RegisterAccountCommand request, CancellationToken cancellationToken);
    Task<AccountResult> VerifyAsync(VerifyEmailCommand request, CancellationToken cancellationToken);
    Task<AccountResult> ForgotAsync(string email, CancellationToken cancellationToken);
    Task<AccountResult> ResetAsync(Guid id, string code, string password, CancellationToken cancellationToken);
}

public interface IAccountEmail
{
    Task SendChangeCodeAsync(string email, string code, bool currentAddress, CancellationToken token);
    Task NotifyEmailChangedAsync(string email, CancellationToken token);
    Task SendInvitationAsync(string email, Guid id, string code, CancellationToken token);
    Task NotifyPasswordChangedAsync(string email, CancellationToken cancellationToken);
    Task SendAsync(string email, string code, bool resetPassword, CancellationToken cancellationToken);
}
