using Infrastructure.Persistence;
using Infrastructure.Persistence.Configurations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Identity;

public sealed class OwnerSetup(ApplicationDbContext context, UserManager<Account> users)
{
    public async Task InitializeAsync(string email, string password, string nickname, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(nickname);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        await using var transaction = await context.Database.BeginTransactionAsync(token);
        var owner = await context.Users.SingleAsync(x => x.Id == AccountsConfiguration.OwnerId, token);
        if (owner.Email != null || owner.PasswordHash != null)
            throw new InvalidOperationException("The owner has already been initialized.");

        owner.UserName = owner.Id.ToString("N");
        owner.Email = email.Trim();
        owner.EmailConfirmed = true;
        owner.FirstName = owner.Nickname = nickname.Trim();
        owner.NormalizedNickname = Account.NormalizeNick(nickname);
        var result = await users.AddPasswordAsync(owner, password);
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join(", ", result.Errors.Select(e => e.Code)));

        await transaction.CommitAsync(token);
    }
}
