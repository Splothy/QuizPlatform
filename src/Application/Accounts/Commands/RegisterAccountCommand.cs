using Domain.Accounts;
using FluentValidation;
using MediatR;

namespace Application.Accounts.Commands;

public sealed record RegisterAccountCommand(
    string Email, string Password, string FirstName, string LastName, string Nickname,
    string ProfileType) : IRequest<AccountResult>;

public sealed class RegisterAccountCommandValidator : AbstractValidator<RegisterAccountCommand>
{
    public RegisterAccountCommandValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(254);
        RuleFor(x => x.Password).NotEmpty().MinimumLength(12).MaximumLength(128);
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Nickname).NotEmpty();
        RuleFor(x => x.ProfileType).IsEnumName(typeof(ProfileType), caseSensitive: false);
    }
}

public sealed class RegisterAccountCommandHandler(IAccountRegistration registration)
    : IRequestHandler<RegisterAccountCommand, AccountResult>
{
    public Task<AccountResult> Handle(RegisterAccountCommand request, CancellationToken cancellationToken)
        => registration.RegisterAsync(request, cancellationToken);
}
