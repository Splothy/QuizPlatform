using MediatR;

namespace Application.Quizzes.Editor;

public sealed record TrashQuiz(Guid Id) : IRequest;
public sealed record RestoreQuiz(Guid Id) : IRequest;
public sealed record PurgeQuiz(Guid Id) : IRequest;

public sealed class TrashCommands(IQuizTrash trash) :
    IRequestHandler<TrashQuiz>,
    IRequestHandler<RestoreQuiz>,
    IRequestHandler<PurgeQuiz>
{
    public Task Handle(TrashQuiz request, CancellationToken token)
        => trash.MoveAsync(request.Id, token);

    public Task Handle(RestoreQuiz request, CancellationToken token)
        => trash.RestoreAsync(request.Id, token);

    public Task Handle(PurgeQuiz request, CancellationToken token)
        => trash.PurgeAsync(request.Id, token);
}
