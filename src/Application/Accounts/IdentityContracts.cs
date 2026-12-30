using Domain.Accounts;

namespace Application.Accounts;

public interface IAccountAccess
{
    Task<string?> GetRoleAsync(Guid id);
    Task<bool> SetRoleAsync(Guid id, string role, CancellationToken token);
}

public sealed record SessionData(Guid Id, bool Pending, DateTime ExpiresAt);
public sealed record SessionAccount(Guid Id, string? Email, string FirstName, string LastName, string Nickname,
    ProfileType ProfileType, bool TwoFactorEnabled, byte Avatar = 0);
public sealed record SessionInfo(SessionData Session, SessionAccount Account, string Role, bool Maintenance = false);

public interface ISessionStore
{
    Task<SessionInfo?> LoginAsync(string email, string password, CancellationToken token);
    Task<(bool HasPassword, bool GoogleLinked)> MethodsAsync(Guid id, CancellationToken token);
    Task<SessionInfo?> GetAsync(Guid id, CancellationToken token);
    Task<SessionInfo?> CompleteAsync(SessionInfo current, string code, bool recovery,
        CancellationToken token);
    Task<string?> SetupAsync(SessionInfo current);
    Task<(SessionInfo Session, string[] Codes)?> EnableAsync(SessionInfo current,
        string code, CancellationToken token);
    Task<bool> DisableAsync(SessionInfo current, string code, bool recovery, CancellationToken token);
    Task<bool> ConsumeAsync(Guid id, CancellationToken token);
    Task RevokeAllAsync(Guid accountId, CancellationToken token);
}

public interface IGoogleAccounts
{
    const string Provider = "Google";
    Task<Guid?> FindAsync(string subject);
    Task<SessionInfo?> SignInAsync(Guid id, CancellationToken token);
    Task<Guid?> CreateAsync(string subject, string email, string firstName,
        string lastName, string nickname, ProfileType type, CancellationToken token);
    Task<bool> AddPasswordAsync(Guid id, string password, CancellationToken token);
    Task<bool> UnlinkAsync(Guid id, string password, CancellationToken token);
    Task<bool> LinkAsync(Guid id, string subject, string email);
}
