using MediatR;

namespace Application.Administration;

public sealed record SubmitReport(ReportInput Report) : IRequest<Guid>;
public sealed record DecideReport(Guid Id, Decision Decision) : IRequest;
public sealed record ModerateQuiz(Guid Id, Decision Decision) : IRequest;
public sealed record RequestReview(Guid Id, bool Withdraw) : IRequest;

public sealed class ModerationCommands(IModeration moderation) :
    IRequestHandler<SubmitReport, Guid>,
    IRequestHandler<DecideReport>,
    IRequestHandler<ModerateQuiz>,
    IRequestHandler<RequestReview>
{
    public Task<Guid> Handle(SubmitReport request, CancellationToken token)
        => moderation.SubmitAsync(request.Report, token);

    public Task Handle(DecideReport request, CancellationToken token)
        => moderation.DecideAsync(request.Id, request.Decision, true, token);

    public Task Handle(ModerateQuiz request, CancellationToken token)
        => moderation.DecideAsync(request.Id, request.Decision, false, token);

    public Task Handle(RequestReview request, CancellationToken token)
        => moderation.ReviewAsync(request.Id, request.Withdraw, token);
}
