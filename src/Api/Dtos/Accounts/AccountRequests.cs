using System.ComponentModel.DataAnnotations;

namespace Api.Dtos.Accounts;

public sealed record LoginDto(
    [EmailAddress, MaxLength(254)] string Email,
    [MaxLength(128)] string Password);

public sealed record ForgotPasswordDto([EmailAddress, MaxLength(254)] string Email);

public sealed record ResetPasswordDto(Guid RequestId,
    [RegularExpression("^[0-9]{6}$")] string Code,
    [StringLength(128, MinimumLength = 12)] string Password);

public sealed record FactorDto([StringLength(64, MinimumLength = 6)] string Code, bool Recovery = false);

public sealed record GoogleProfileDto(
    [Required, MaxLength(100)] string FirstName,
    [Required, MaxLength(100)] string LastName,
    [Required] string Nickname,
    [Required] string ProfileType);

public sealed record PasswordDto([StringLength(128, MinimumLength = 12)] string Password);

public sealed record AccountProofDto([MaxLength(128)] string? Password = null,
    [StringLength(64, MinimumLength = 6)] string? Code = null, bool Recovery = false);

public sealed record ChangeEmailDto([Required, EmailAddress, MaxLength(254)] string NewEmail,
    [Required] AccountProofDto Proof);

public sealed record ConfirmEmailDto(Guid RequestId, [Required, RegularExpression("^[0-9]{6}$")] string OldCode,
    [Required, RegularExpression("^[0-9]{6}$")] string NewCode);

public sealed record DeleteAccountDto(bool Confirm, [Required] AccountProofDto Proof);

public sealed record RestoreAccountDto([Required] AccountProofDto Proof, [EmailAddress, MaxLength(254)] string? Email = null);

public sealed record SuggestNicknameDto([Required, MaxLength(100)] string FirstName);
