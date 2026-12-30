using System.ComponentModel.DataAnnotations;

namespace Application.Administration;

public sealed record Page<T>(IReadOnlyList<T> Items, int Total, int PageNumber, int PageSize);

public sealed class ListOptions
{
    [Range(1, 1000000)] public int Page { get; init; } = 1;
    [Range(1, 100)] public int PageSize { get; init; } = 25;
    [MaxLength(255)] public string? Search { get; init; }
    public bool Descending { get; init; }
}

public sealed record AvatarInput([Required, RegularExpression("^(character|clothing)$")] string Kind,
    [Required, MaxLength(100)] string Name, [Required, RegularExpression("^[a-z0-9_-]{1,80}$")] string AssetKey,
    bool Enabled = true);

public sealed record ProfileInput([Required, MaxLength(100)] string FirstName,
    [Required, MaxLength(100)] string LastName, [Required] string Nickname, [Required] string ProfileType);

public sealed record BlockInput([Required, MaxLength(1000)] string Reason, bool IncludeQuizzes,
    int? Days = null, DateTimeOffset? Until = null, bool Permanent = false);

public sealed record Limits([Range(1, int.MaxValue)] int? QuizLimit = null,
    [Range(1, int.MaxValue)] int? QuestionLimit = null, [Range(1, int.MaxValue)] int? StorageMb = null,
    [Range(1, int.MaxValue)] int? PlayerLimit = null);

public sealed record SettingsInput([Required] Limits Defaults, [Required] Limits AdminMaximum,
    [Range(1, int.MaxValue)] int ConcurrentGames, [Range(1, 36500)] int InvitationDays,
    [Range(1, 36500)] int DetailRetentionDays, bool RegistrationEnabled, bool Maintenance,
    [Range(1, 20)] int LoginAttempts = 5, [Range(1, 1440)] int LockoutMinutes = 15);

public sealed record UserRow(Guid Id, string? Email, string FirstName, string LastName, string Nickname,
    string ProfileType, string Role, bool TwoFactorEnabled, DateTime? BlockedUntil,
    bool BlockQuizzes, DateTime? DeletedAt, int Quizzes, Limits Overrides);

public sealed record ReportInput([Required] string Reason, [MaxLength(1000)] string? Comment,
    Guid? QuizId = null, Guid? UserId = null);

public sealed record Decision([Required] string Action, [Required, MaxLength(1000)] string Reason,
    BlockInput? Block = null);

public sealed class AdminException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
    public static AdminException Invalid(string message) => new(400, message);
    public static AdminException Forbidden() => new(403, "This operation is not allowed.");
    public static AdminException Missing() => new(404, "Record not found.");
    public static AdminException Conflict(string message) => new(409, message);
}
