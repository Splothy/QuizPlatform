using Domain.Accounts;
using FluentValidation;
using MediatR;

namespace Application.Accounts.Commands;

public sealed record ChangeRole(Guid Id, string Role) : IRequest<bool>;

public sealed class ChangeRoleValidator : AbstractValidator<ChangeRole>
{
    public ChangeRoleValidator()
        => RuleFor(x => x.Role).Must(role => role is AccountRoles.Admin or AccountRoles.User)
            .WithMessage("Choose User or Admin.");
}

public sealed class RoleCommands(IAccountAccess accounts) :
    IRequestHandler<ChangeRole, bool>
{
    public Task<bool> Handle(ChangeRole request, CancellationToken token)
        => accounts.SetRoleAsync(request.Id, request.Role, token);
}
