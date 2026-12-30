using System.Collections.Concurrent;
using Application.Accounts;

namespace Tests.Common;

public sealed class TestAccountEmail : IAccountEmail
{
    public ConcurrentDictionary<string, string> Codes { get; } = new();

    public ConcurrentBag<string> PasswordChanges { get; } = [];
    public ConcurrentBag<string> EmailChanges { get; } = [];

    public Task SendChangeCodeAsync(string email, string code, bool currentAddress, CancellationToken token)
        => SendAsync(email, code, false, token);

    public Task NotifyEmailChangedAsync(string email, CancellationToken token)
    {
        EmailChanges.Add(email);
        return Task.CompletedTask;
    }

    public Task SendInvitationAsync(string email, Guid id, string code, CancellationToken token)
        => SendAsync(email, code, false, token);

    public Task NotifyPasswordChangedAsync(string email, CancellationToken cancellationToken)
    {
        PasswordChanges.Add(email);
        return Task.CompletedTask;
    }

    public Task SendAsync(string email, string code, bool resetPassword, CancellationToken cancellationToken)
    {
        if (email == "quota@example.test") throw new HttpRequestException("Quota exceeded");
        Codes[email] = code;
        return Task.CompletedTask;
    }
}
