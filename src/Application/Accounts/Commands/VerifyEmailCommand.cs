using FluentValidation;
using MediatR;

namespace Application.Accounts.Commands;

public sealed record VerifyEmailCommand(Guid RequestId, string? Code, string? Nickname = null,
    string? Continuation = null, string? Password = null) : IRequest<AccountResult>;

public sealed class VerifyEmailCommandValidator : AbstractValidator<VerifyEmailCommand>
{
    public VerifyEmailCommandValidator()
    {
        RuleFor(x => x.RequestId).NotEmpty();
        RuleFor(x => x.Password).NotEmpty().Length(12, 128).When(x => x.Password != null);
        When(x => x.Continuation == null, () => RuleFor(x => x.Code).NotEmpty().Matches("^[0-9]{6}$"))
            .Otherwise(() =>
            {
                RuleFor(x => x.Continuation).NotEmpty().MaximumLength(128);
                RuleFor(x => x.Nickname).NotEmpty();
            });
    }
}

public sealed class VerifyEmailCommandHandler(IAccountRegistration registration)
    : IRequestHandler<VerifyEmailCommand, AccountResult>
{
    public Task<AccountResult> Handle(VerifyEmailCommand request, CancellationToken cancellationToken)
        => registration.VerifyAsync(request, cancellationToken);
}
