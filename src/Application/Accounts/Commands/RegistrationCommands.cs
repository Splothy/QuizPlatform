using MediatR;

namespace Application.Accounts.Commands;

public sealed record InviteUser(InviteInput Input) : IRequest<AccountResult>;
public sealed record ForgotPassword(string Email) : IRequest<AccountResult>;
public sealed record ResetPassword(Guid RequestId, string Code, string Password) : IRequest<AccountResult>;

public sealed class RegistrationCommands(IAccountRegistration registration) :
    IRequestHandler<InviteUser, AccountResult>,
    IRequestHandler<ForgotPassword, AccountResult>,
    IRequestHandler<ResetPassword, AccountResult>
{
    public Task<AccountResult> Handle(InviteUser request, CancellationToken token)
        => registration.InviteAsync(request.Input, token);

    public Task<AccountResult> Handle(ForgotPassword request, CancellationToken token)
        => registration.ForgotAsync(request.Email, token);

    public Task<AccountResult> Handle(ResetPassword request, CancellationToken token)
        => registration.ResetAsync(request.RequestId, request.Code, request.Password, token);
}
