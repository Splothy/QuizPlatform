using MediatR;

namespace Application.Administration;

public sealed record ProposeCategory(string Name) : IRequest<Guid>;
public sealed record ReviewCategory(Guid Id, string Decision, Guid? CategoryId, string? Reason) : IRequest;

public sealed class ProposalCommands(ICategoryProposals proposals) :
    IRequestHandler<ProposeCategory, Guid>,
    IRequestHandler<ReviewCategory>
{
    public Task<Guid> Handle(ProposeCategory request, CancellationToken token)
        => proposals.SubmitAsync(request.Name, token);

    public Task Handle(ReviewCategory request, CancellationToken token)
        => proposals.DecideAsync(request.Id, request.Decision, request.CategoryId, request.Reason, token);
}
