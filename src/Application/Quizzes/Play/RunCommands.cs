using Application.Quizzes.Live;
using FluentValidation;
using MediatR;

namespace Application.Quizzes.Play;

public enum RunAction { State, Rotate, Close, Stop }
public sealed record ConfigureRun(Guid QuizId, CreateRun Input, bool Catalog, bool Check, Player? Host = null)
    : IRequest<object>;
public sealed record ManageRun(Guid Id, RunAction Action, Player? Administrator = null) : IRequest<object>;
public sealed record SchedulePoll(Guid QuizId, Guid QuestionId, DateTimeOffset? ClosesAt) : IRequest;
public sealed record GrantAttempts(Guid RunId, Guid ParticipantId, int Count) : IRequest;
public sealed record JoinInvitation(Player Player, JoinRun Input) : IRequest<object>
{
    public string? Code => Normalize(Input.Code);

    private static string? Normalize(string? input)
    {
        var code = input?.Trim();
        return code?.Length == 7 && code[3] == ' ' ? code.Remove(3, 1) : code;
    }
}

public sealed class JoinInvitationValidator : AbstractValidator<JoinInvitation>
{
    public JoinInvitationValidator()
    {
        RuleFor(x => x.Code).Must((request, code) => code == null
            ? request.Input.Key.HasValue
            : request.Input.Key == null && code.Length == 6 && code.All(char.IsAsciiDigit))
            .WithMessage("Supply a six digit code or invitation key.");
    }
}

public sealed class ConfigureRunValidator : AbstractValidator<ConfigureRun>
{
    public ConfigureRunValidator()
    {
        When(x => x.Input.Live == null, () => RuleFor(x => x.Input.Rules).NotNull().OverridePropertyName("rules"))
            .Otherwise(() =>
            {
                RuleFor(x => x.Host).NotNull();
                RuleFor(x => x.Input.ClosesAt).Null().OverridePropertyName("closesAt");
            });
    }
}

public sealed class ManageRunValidator : AbstractValidator<ManageRun>
{
    public ManageRunValidator()
    {
        RuleFor(x => x.Action).IsInEnum();
        RuleFor(x => x.Administrator).Must(actor => actor is { Admin: true })
            .When(x => x.Action == RunAction.Stop);
    }
}

public sealed class GrantAttemptsValidator : AbstractValidator<GrantAttempts>
{
    public GrantAttemptsValidator() => RuleFor(x => x.Count).GreaterThan(0);
}

public sealed class RunCommands(IPlayRuns runs, IPlayEntry entry, ILiveGame live, ISender sender) :
    IRequestHandler<ConfigureRun, object>, IRequestHandler<JoinInvitation, object>,
    IRequestHandler<ManageRun, object>, IRequestHandler<SchedulePoll>, IRequestHandler<GrantAttempts>
{
    public Task<object> Handle(ConfigureRun request, CancellationToken token)
        => request.Input.Live == null
            ? runs.ConfigureAsync(request.QuizId, request.Input, request.Catalog, request.Check, token)
            : live.CreateAsync(request.QuizId, request.Host!, request.Input, request.Check, token);

    public async Task<object> Handle(JoinInvitation request, CancellationToken token)
    {
        var input = request.Input with { Code = request.Code };
        return await live.JoinAsync(request.Player, input, token)
            ?? await entry.RulesAsync(request.Player, null, input, token);
    }

    public async Task<object> Handle(ManageRun request, CancellationToken token)
    {
        if (request.Action == RunAction.Stop && await live.IsLiveAsync(request.Id, token))
            return await sender.Send(new LiveCommand(request.Id, request.Administrator!, LiveAction.Stop, new(0)), token);
        return await runs.ManageAsync(request.Id, request.Action, token);
    }

    public Task Handle(SchedulePoll request, CancellationToken token)
        => runs.ScheduleAsync(request.QuizId, request.QuestionId, request.ClosesAt, token);

    public Task Handle(GrantAttempts request, CancellationToken token)
        => runs.GrantAsync(request.RunId, request.ParticipantId, request.Count, token);
}
