using MediatR;

namespace Application.Administration;

public sealed record ReadNotices(Guid? Id) : IRequest;

public sealed class NoticeCommands(INotices notices) :
    IRequestHandler<ReadNotices>
{
    public Task Handle(ReadNotices request, CancellationToken token)
        => notices.ReadAsync(request.Id, token);
}
