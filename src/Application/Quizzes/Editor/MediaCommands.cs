using Application.Common.Interfaces.Services;
using MediatR;

namespace Application.Quizzes.Editor;

public sealed record UploadMedia(Stream Content, bool Lossless) : IRequest<Guid>;
public sealed record ImportMedia(Guid ImageId, bool Lossless) : IRequest<Guid>;
public sealed record CleanMedia(Guid? Id) : IRequest<int>;

public sealed class MediaCommands(IMediaLibrary library, IMediaCleanup cleanup, ICurrentAccount actor) :
    IRequestHandler<UploadMedia, Guid>,
    IRequestHandler<ImportMedia, Guid>,
    IRequestHandler<CleanMedia, int>
{
    public Task<Guid> Handle(UploadMedia request, CancellationToken token)
        => library.UploadAsync(request.Content, request.Lossless, token);

    public Task<Guid> Handle(ImportMedia request, CancellationToken token)
        => library.ImportAsync(request.ImageId, request.Lossless, token);

    public Task<int> Handle(CleanMedia request, CancellationToken token)
        => cleanup.CleanOwnedAsync(actor.Id, request.Id, token);
}
