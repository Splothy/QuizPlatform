using MediatR;

namespace Application.Administration;

public sealed record SaveAvatar(Guid? Id, AvatarInput Input) : IRequest<Guid>;
public sealed record DeleteAvatar(Guid Id) : IRequest;

public sealed class AvatarCommands(IAvatarCatalog catalog) :
    IRequestHandler<SaveAvatar, Guid>,
    IRequestHandler<DeleteAvatar>
{
    public Task<Guid> Handle(SaveAvatar request, CancellationToken token)
        => catalog.SaveAsync(request.Id, request.Input, token);

    public Task Handle(DeleteAvatar request, CancellationToken token)
        => catalog.DeleteAsync(request.Id, token);
}
