using MediatR;

namespace Application.Administration;

public sealed record EditUser(Guid Id, ProfileInput Profile) : IRequest;
public sealed record BlockUser(Guid Id, BlockInput Block) : IRequest;
public sealed record UnblockUser(Guid Id) : IRequest;
public sealed record DeleteUser(Guid Id) : IRequest;
public sealed record RestoreUser(Guid Id) : IRequest;
public sealed record SetUserLimits(Guid Id, Limits Limits) : IRequest;

public sealed class UserCommands(IUserAdministration users) :
    IRequestHandler<EditUser>,
    IRequestHandler<BlockUser>,
    IRequestHandler<UnblockUser>,
    IRequestHandler<DeleteUser>,
    IRequestHandler<RestoreUser>,
    IRequestHandler<SetUserLimits>
{
    public Task Handle(EditUser request, CancellationToken token)
        => users.EditAsync(request.Id, request.Profile, token);

    public Task Handle(BlockUser request, CancellationToken token)
        => users.BlockAsync(request.Id, request.Block, token);

    public Task Handle(UnblockUser request, CancellationToken token)
        => users.UnblockAsync(request.Id, token);

    public Task Handle(DeleteUser request, CancellationToken token)
        => users.DeleteAsync(request.Id, token);

    public Task Handle(RestoreUser request, CancellationToken token)
        => users.RestoreAsync(request.Id, token);

    public Task Handle(SetUserLimits request, CancellationToken token)
        => users.LimitsAsync(request.Id, request.Limits, token);
}
