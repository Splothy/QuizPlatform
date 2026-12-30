using Domain.Accounts;
using Microsoft.AspNetCore.Identity;

namespace Infrastructure.Identity;

public sealed class Account : IdentityUser<Guid>
{
    public required string FirstName { get; set; }
    public required string LastName { get; set; }
    public required string Nickname { get; set; }
    public byte Avatar { get; set; }
    public required string NormalizedNickname { get; set; }
    public ProfileType ProfileType { get; set; }
    public DateTime? RegisteredAt { get; set; }
    public string? RegistrationMethod { get; set; }
    public DateTime? DeletedAt { get; set; }
    public bool BlockQuizzes { get; set; }
    public int? QuizLimit { get; set; }
    public int? QuestionLimit { get; set; }
    public int? StorageMb { get; set; }
    public int? PlayerLimit { get; set; }
    public DateTime? BlockedUntil { get; set; }

    public static string NormalizeNick(string nickname) => nickname.Trim().Normalize().ToUpperInvariant();

    public void UpdateProfile(string firstName, string lastName, string nickname, ProfileType type)
    {
        FirstName = firstName.Trim();
        LastName = lastName.Trim();
        Nickname = nickname.Trim();
        NormalizedNickname = NormalizeNick(nickname);
        ProfileType = type;
    }

    public static Account Create(Guid id, string email, string firstName, string lastName,
        string nickname, ProfileType type) => new()
    {
        Id = id,
        UserName = id.ToString("N"),
        Email = email.Trim(),
        EmailConfirmed = true,
        FirstName = firstName.Trim(),
        LastName = lastName.Trim(),
        Nickname = nickname.Trim(),
        NormalizedNickname = NormalizeNick(nickname),
        ProfileType = type,
        LockoutEnabled = true
    };
}
