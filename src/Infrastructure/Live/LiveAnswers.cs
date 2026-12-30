using Application.Quizzes.Editor;
using Application.Quizzes.Live;
using Application.Quizzes.Play;
using Domain.Quizzes.Live;
using Infrastructure.Play;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Live;

internal sealed class QueuedAnswer(LiveGame game, LiveCommand command, DateTime received, CancellationToken token)
    : QueuedWrite<object>(token, command.Input.Revision)
{
    public LiveGame Game => game;
    public LiveCommand Command => command;
    public DateTime Received => received;
}

public sealed partial class LiveGame
{
    // The leader owns the shared transaction. Every request keeps its own arrival time and result.
    internal async Task ExecuteAnswersAsync(List<QueuedAnswer> batch)
    {
        if (batch.Count > 1)
        {
            // One client disconnecting must not roll back answers from other players.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            if (await TryBatchAsync(batch, timeout.Token)) return;
            db.ChangeTracker.Clear();
        }

        // A deadline or a revision change needs the normal per-request tick and replay checks.
        foreach (var item in batch)
        {
            try
            {
                var result = await item.Game.ExecuteLockedAsync(item.Command, item.Received, item.Token);
                item.Completion.SetResult(result);
            }
            catch (Exception error) { item.Completion.SetException(error); }
        }
    }

    private async Task<bool> TryBatchAsync(List<QueuedAnswer> batch, CancellationToken token)
    {
        var command = batch[0].Command;
        await using var tx = await BeginWriteAsync(command.Id, token);
        var room = await LockRoomAsync(command.Id, token);
        if (room.Phase != Phase.Question || room.PausedAt != null || room.Revision != command.Input.Revision ||
            room.NextCheck <= batch.Max(x => x.Received)) return false;

        var players = batch.Select(x => x.Command.Actor.Id).Distinct().ToArray();
        var game = await LoadAsync(command.Id, token, batch.Min(x => x.Received), locked: room, senders: players);
        if (!room.Active) return false;
        var votes = game.Current.PollId is Guid poll ? await attempts.LockVotesAsync(poll, players, token) : null;
        var results = new object[batch.Count];
        var changed = false;
        for (var i = 0; i < batch.Count; i++)
        {
            var item = batch[i];
            var answer = item.Command.Answer!;
            try
            {
                var seat = await AuthorizeAsync(game, item.Command.Actor, token);
                if (room.Phase != Phase.Question)
                {
                    if (seat == null || !await ReplayedAsync(game, seat, answer, token))
                        throw EditorException.Conflict("Game state changed.");
                    results[i] = new { accepted = true, replay = true, room.Revision, phase = room.Phase.ToString().ToLowerInvariant() };
                    continue;
                }
                if (!await SubmitAsync(game, seat, answer, item.Received, token, votes))
                {
                    results[i] = new { accepted = true, replay = true, room.Revision };
                    continue;
                }
            }
            catch (EditorException error)
            {
                results[i] = error;
                continue;
            }
            changed = true;
            await CloseIfReadyAsync(game, item.Received, token);
            results[i] = new { accepted = true, room.Revision, phase = room.Phase.ToString().ToLowerInvariant() };
        }

        if (changed) await CommitAsync(game, token, progress: room.Phase == Phase.Question);
        else await tx.CommitAsync(token);
        for (var i = 0; i < batch.Count; i++)
        {
            if (results[i] is EditorException error) batch[i].Completion.SetException(error);
            else batch[i].Completion.SetResult(results[i]);
        }
        return true;
    }

    private async Task<bool> SubmitAsync(LiveRound game, LiveSeat? seat, AnswerInput? answer, DateTime received,
        CancellationToken token, Attempts.Votes? votes = null)
    {
        if (seat?.Connection == null || game.Room.Phase != Phase.Question || game.Room.PausedAt != null ||
            answer == null || answer.QuestionId != game.Current.Id)
            throw EditorException.Conflict("Question unavailable.");
        var previous = (seat.Pending, seat.Confirmed);
        if (!game.Submit(seat, answer, received)) return false;
        if (game.Current.PollId is Guid poll)
        {
            votes ??= await attempts.LockVotesAsync(poll, [seat.PlayerId], token);
            try { attempts.Vote(votes, seat.PlayerId, answer.Answer.Selected!); }
            catch (EditorException)
            {
                (seat.Pending, seat.Confirmed) = previous;
                throw;
            }
        }
        return true;
    }

    private async Task<bool> CloseIfReadyAsync(LiveRound game, DateTime received, CancellationToken token)
    {
        if (!game.AllAnswered(received)) return false;
        if (game.Others.HasValue)
        {
            var loaded = game.Seats.Select(s => s.Id).ToArray();
            game.Seats.AddRange(await db.LiveSeats.Where(s => s.RunId == game.Room.Id && !loaded.Contains(s.Id))
                .ToListAsync(token));
            game.Others = null;
        }
        await CloseAsync(game, received, token);
        return true;
    }
}
