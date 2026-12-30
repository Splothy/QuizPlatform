using System.Security.Cryptography;
using System.Text;
using Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Identity;

public sealed class EmailCodes(ApplicationDbContext db, IDataProtectionProvider protection, TimeProvider clock)
{
    private readonly IDataProtector codes = protection.CreateProtector("QuizPlatform.EmailCode.v1");

    public static string Generate() => RandomNumberGenerator.GetInt32(1000000).ToString("D6");

    public void Protect(EmailChallenge challenge, string value)
        => challenge.ProtectedCode = codes.Protect(challenge.Id + value);

    public async Task<EmailChallenge?> ReadLockedAsync(Guid id, string purpose, CancellationToken token)
    {
        var challenge = await db.EmailChallenges
            .FromSqlInterpolated($"SELECT * FROM email_challenges WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(token);
        return challenge != null && challenge.ExpiresAt > clock.GetUtcNow().UtcDateTime &&
            challenge.Purpose == purpose && challenge.Failures < 5 ? challenge : null;
    }

    public bool Matches(EmailChallenge challenge, string value)
    {
        if (challenge.CreatedAt.AddMinutes(10) <= clock.GetUtcNow().UtcDateTime ||
            challenge.ContinuationHash != null) return false;
        try
        {
            var expected = codes.Unprotect(challenge.ProtectedCode);
            return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected),
                Encoding.UTF8.GetBytes(challenge.Id + value));
        }
        catch (CryptographicException) { return false; }
    }
}
