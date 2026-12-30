using Application.Quizzes.Editor;
using Application.Quizzes.Play;
using MediatR;

namespace Application.Quizzes.Live;

public sealed record LiveOptions(bool Individual = false, bool LateJoin = false, bool TopFive = true);
public sealed record LiveIdentity(Guid RunId, Guid PlayerId, Guid Device, Guid? SessionId, bool Host, bool Guest);
public sealed record LiveInput(long Revision, Guid? QuestionId = null, bool Confirm = false,
    bool? Enabled = null, Guid? SeatId = null);
public enum LiveAction { Start, Next, CloseQuestion, LateJoin, Remove, Block, Unblock, Rotate, Stop, Answer }
public sealed record LiveCommand(Guid Id, Player Actor, LiveAction Action, LiveInput Input,
    AnswerInput? Answer = null) : IRequest<object>;
public interface ILiveGame
{
    Task<bool> IsLiveAsync(Guid id, CancellationToken token);
    Task<object> CreateAsync(Guid id, Player host, CreateRun input, bool check, CancellationToken token);
    Task<object?> JoinAsync(Player player, JoinRun input, CancellationToken token);
    Task<object> ViewAsync(Guid id, Player player, CancellationToken token, bool roster = false);
    Task<AuthorizedImage> OpenImageAsync(Guid id, Player player, Guid asset, CancellationToken token);
    Task<LiveIdentity> TicketAsync(Guid id, Player player, Guid? session, CancellationToken token);
    Task<object> ExecuteAsync(LiveCommand command, CancellationToken token);
}
public sealed class LiveCommands(ILiveGame game) : IRequestHandler<LiveCommand, object>
{
    public Task<object> Handle(LiveCommand command, CancellationToken token) => game.ExecuteAsync(command, token);
}

public sealed record LobbySeat(Guid Id, string Name, string[] Avatar);

public interface ILiveEvents
{
    Task LobbyAsync(Guid run, long revision, LobbySeat[] updated, Guid[] removed);
    Task ChangedAsync(Guid run, long revision, string? hostOnly = null);
    Task ProgressAsync(Guid run, long revision, string host, int answered, int total);
    void Disconnect(string connection);
    Task CompleteAsync(Guid run, long revision);
}
