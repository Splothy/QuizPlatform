using Domain.Accounts;
using FluentValidation;
using MediatR;

namespace Application.Accounts.Commands;

public sealed record UpdateProfile(string FirstName, string LastName, string Nickname, string ProfileType, byte? Avatar = null)
    : IRequest<AccountResult>;

// GoogleSubject and SessionId are supplied by the API from verified authentication tickets only.
public sealed record AccountProof(string? Password, string? GoogleSubject, string? Code, bool Recovery);
public sealed record RequestEmailChange(Guid SessionId, string NewEmail, AccountProof Proof) : IRequest<AccountResult>;
public sealed record ConfirmEmailChange(Guid SessionId, Guid RequestId, string OldCode, string NewCode)
    : IRequest<AccountResult>;
public sealed record DeleteMyAccount(Guid SessionId, AccountProof Proof) : IRequest<AccountResult>;
public sealed record RestoreMyAccount(string? Email, AccountProof Proof) : IRequest<AccountResult>;

public sealed class UpdateProfileValidator : AbstractValidator<UpdateProfile>
{
    public UpdateProfileValidator()
    {
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Nickname).NotEmpty();
        RuleFor(x => x.Avatar).LessThanOrEqualTo((byte)3);
        RuleFor(x => x.ProfileType).IsEnumName(typeof(ProfileType), caseSensitive: false);
    }
}

public sealed class ManageAccountHandler(IAccountManagement accounts) :
    IRequestHandler<UpdateProfile, AccountResult>, IRequestHandler<RequestEmailChange, AccountResult>,
    IRequestHandler<ConfirmEmailChange, AccountResult>, IRequestHandler<DeleteMyAccount, AccountResult>,
    IRequestHandler<RestoreMyAccount, AccountResult>
{
    public Task<AccountResult> Handle(UpdateProfile request, CancellationToken token) => accounts.EditAsync(request, token);
    public Task<AccountResult> Handle(RequestEmailChange request, CancellationToken token) => accounts.RequestAsync(request, token);
    public Task<AccountResult> Handle(ConfirmEmailChange request, CancellationToken token) => accounts.ConfirmAsync(request, token);
    public Task<AccountResult> Handle(DeleteMyAccount request, CancellationToken token) => accounts.DeleteAsync(request, token);
    public Task<AccountResult> Handle(RestoreMyAccount request, CancellationToken token) => accounts.RestoreAsync(request, token);
}
