using Application.Quizzes.Editor;
using Domain.Quizzes.Editor;
using Domain.Quizzes.Play;
using MediatR;
using Application.Quizzes.Live;

namespace Application.Quizzes.Play;

public sealed record Player(Guid Id, Guid Device, bool Guest, string Name, string PrivateName,
    bool Admin = false, Guid? BlockedAccount = null)
{
    public string DisplayName(string? requested, bool catalog = false)
    {
        var name = requested?.Trim();
        if (name?.Length > QuizLimits.PlayerName)
            throw new EditorException(400, "Name too long.", new()
            {
                ["name"] = [$"Виберіть ігрове ім’я до {QuizLimits.PlayerName} символів."]
            });
        if (!string.IsNullOrEmpty(name) && (!catalog || Guest)) return name;
        if (Name.Length <= QuizLimits.PlayerName) return Name;

        // Only shorten the automatic display label. Keep whole graphemes and the original nickname.
        var end = 0;
        while (end < QuizLimits.PlayerName - 1)
        {
            var next = end + System.Globalization.StringInfo.GetNextTextElementLength(Name.AsSpan(end));
            if (next >= QuizLimits.PlayerName) break;
            end = next;
        }
        return Name[..end] + "…";
    }
}

public sealed record CreateRun(PlayRules? Rules = null, DateTimeOffset? ClosesAt = null, LiveOptions? Live = null,
    Guid? VersionId = null);
public sealed record JoinRun(string? Code = null, Guid? Key = null, string? Name = null, Guid[]? Avatar = null);
public sealed record StartInput(Guid RequestId, Guid TabId, Guid VersionId, Guid? Key = null, string? Name = null);
public sealed record AnswerInput(Guid QuestionId, Guid RequestId, long Revision, ResponseInput Answer,
    bool Confirm = true);
public sealed record Tab(Guid Id, long Epoch);
public sealed class AttemptTabConflict(long epoch) : Exception("Another tab controls this attempt.")
{
    public long Epoch { get; } = epoch;
}
public sealed record StartAttempt(Guid Id, bool Catalog, Player Player, StartInput Input) : IRequest<object>;
public enum ActionKind { Current, Heartbeat, TakeOver, Navigate, Answer, Finish, Expire, Media }
public sealed record PlayAction(Guid AttemptId, Player Player, Tab Tab, ActionKind Kind,
    Guid? Target = null, AnswerInput? Answer = null, bool Confirm = false) : IRequest<object>;

public interface IAttempts
{
    Task<object> StartAsync(StartAttempt command, CancellationToken token);
    Task<object> ApplyAsync(PlayAction command, CancellationToken token);
}

public sealed class PlayCommands(IAttempts attempts) : IRequestHandler<StartAttempt, object>,
    IRequestHandler<PlayAction, object>
{
    public Task<object> Handle(StartAttempt command, CancellationToken token) => attempts.StartAsync(command, token);
    public Task<object> Handle(PlayAction command, CancellationToken token) => attempts.ApplyAsync(command, token);
}
