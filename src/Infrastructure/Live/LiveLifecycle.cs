using Application.Quizzes.Editor;
using Application.Quizzes.Live;
using Application.Quizzes.Play;
using Domain.Quizzes.Live;
using Domain.Quizzes.Play;
using Infrastructure.Play;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Live;

public sealed partial class LiveGame
{
    private async Task ReleaseCodeAsync(PlayRun run, DateTime at, CancellationToken token)
    {
        await db.ReservedCodes.Where(c => c.Code == run.Code)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ReleaseAt, at.AddDays(1)), token);
        run.Key = null;
        run.Code = null;
    }

    private async Task EndAsync(LiveRound game, DateTime at, string? reason, CancellationToken token)
    {
        var r = game.Room;
        if (!r.Active) return;
        var run = game.Run;
        r.Phase = reason == null ? Phase.Finished : Phase.Cancelled;
        r.EndedAt = run.ClosesAt = at;
        run.Cancelled = reason != null;
        run.Audience = game.Seats.Count(s => s.HasConnected && s.FirstQuestion < game.Layout.Length);
        r.HostConnection = null;
        foreach (var seat in game.Seats) seat.Connection = null;
        run.DetailsUntil = at.AddDays(run.RetentionDays);
        r.PausedAt = r.Deadline = r.NextCheck = null;
        r.Reason = reason;
        r.Revision++;
        await ReleaseCodeAsync(run, at, token);
        if (reason == null) return;

        await db.LiveAnswerBatches.Where(b => b.RunId == r.Id).ExecuteDeleteAsync(token);
        await db.Polls.Where(p => run.Polls.Contains(p.Id)).ExecuteDeleteAsync(token);
        foreach (var seat in game.Seats)
        {
            seat.History = "[]";
            seat.Pending = null;
            seat.Points = seat.TimedMs = seat.Correct = seat.Wrong = seat.TimedCount = 0;
            seat.Confirmed = false;
        }
    }

    private async Task SaveResultsAsync(LiveRound game, IReadOnlyDictionary<Guid, int> places, CancellationToken token)
    {
        var r = game.Room;
        var graded = game.Doc.Questions!.Count(q => q.Type != "poll");
        var batches = db.LiveAnswerBatches.Where(b => b.RunId == r.Id);
        var history = new Dictionary<Guid, List<ResultEntry>>();
        // A game started before migration can have an unsplit prefix.
        if (r.Position > 0) await ReadHistoryAsync(batches.Where(b => b.Part == 0), history, token);

        var split = game.PartitionHistory;
        var groups = game.Seats.Where(s => s.FirstQuestion < game.Layout.Length)
            .GroupBy(s => split ? HistoryPart(s.Id) : 0).OrderBy(g => g.Key).ToArray();
        // Flush at about 4 MiB of UTF-16 report text, even if a group is unusually large.
        const int flushChars = 2 * 1024 * 1024;
        var pending = new List<Attempt>();
        var chars = 0;
        async Task FlushAsync()
        {
            // The room transaction spans all writes. Keep the room and its seats tracked for the response.
            await db.SaveChangesAsync(token);
            foreach (var attempt in pending) db.Entry(attempt).State = EntityState.Detached;
            pending.Clear();
            chars = 0;
        }

        foreach (var group in groups)
        {
            var part = group.Key;
            if (part != 0 && r.Position > 0)
                await ReadHistoryAsync(batches.Where(b => b.Part == part), history, token);
            foreach (var seat in group)
            {
                var attempt = AddResult(game, seat, places.GetValueOrDefault(seat.Id), graded, ResultState(seat, history));
                pending.Add(attempt);
                chars += attempt.State.Length;
                if (chars >= flushChars) await FlushAsync();
            }
            if (pending.Count > 0) await FlushAsync();
        }
        if (groups.Length == 0) await db.SaveChangesAsync(token);
        if (r.Position > 0) await batches.ExecuteDeleteAsync(token);
    }

    private Attempt AddResult(LiveRound game, LiveSeat seat, int place, int graded, string state)
    {
        var r = game.Room;
        var run = game.Run;
        var at = r.EndedAt!.Value;
        var participant = new Participant
        {
            QuizId = run.QuizId, Scope = r.Id, Variant = game.Version.Variant, PlayerId = seat.PlayerId,
            Name = seat.Name, PrivateName = seat.PrivateName, Guest = seat.Guest, Graded = graded,
            Maximum = game.Version.MaxPoints, Started = 1, LivePlace = place,
            LiveWrong = seat.Wrong,
            LiveAverageMs = seat.TimedCount == 0 ? null : seat.TimedMs / seat.TimedCount
        };
        var attempt = new Attempt
        {
            RunId = r.Id, Scope = r.Id, PlayerId = seat.PlayerId, ParticipantId = participant.Id,
            Rules = run.Rules, DeviceId = seat.DeviceId, RequestId = seat.Id,
            State = state,
            StartedAt = seat.JoinedAt > r.StartedAt ? seat.JoinedAt : r.StartedAt!.Value,
            FinishedAt = at, LastSeen = at, QuestionStart = r.OpenedAt!.Value, Position = r.Position,
            Points = seat.Points, Correct = seat.Correct, ExpiresAt = run.DetailsUntil
        };
        seat.AttemptId = attempt.Id;
        participant.MarkActive(attempt.StartedAt);
        participant.Record(attempt, at, place);
        db.Participants.Add(participant);
        db.Attempts.Add(attempt);
        return attempt;
    }

    private async Task CloseAsync(LiveRound game, DateTime at, CancellationToken token)
    {
        if (game.Current.PollId is Guid id)
        {
            var poll = await db.Polls.FindAsync([id], token) ?? throw EditorException.Missing();
            poll.ClosesAt = at;
        }
        game.Grade(at);
        if (game.Room.Position == game.Layout.Length - 1) await EndAsync(game, at, null, token);
    }

    private async Task TickAsync(LiveRound game, DateTime now, CancellationToken token)
    {
        var room = game.Room;
        if (room.Phase == Phase.Lobby)
        {
            if (room.HostLeft?.AddMinutes(2) <= now || room.EmptySince?.AddMinutes(15) <= now)
                await EndAsync(game, now, "lobby-expired", token);
            else if (room.NextCheck <= now || game.Seats.Any(s => s.Joined && s.Connection == null &&
                s.LeftAt <= now.AddSeconds(-LiveSeat.ReconnectSeconds)))
            {
                // No attempt exists in a lobby. Keep moderation records, release abandoned reservations.
                var expired = game.Seats.Where(s => s.Joined && s.Connection == null &&
                    s.LeftAt <= now.AddSeconds(-LiveSeat.ReconnectSeconds)).ToArray();
                foreach (var seat in expired)
                {
                    db.LiveSeats.Remove(seat);
                    game.Seats.Remove(seat);
                }
                if (!game.Seats.Any(s => s.Joined && !s.Guest)) return;
                var invalid = await db.Users.Where(u => (u.DeletedAt != null || u.BlockedUntil > now) &&
                        db.LiveSeats.Any(s => s.RunId == room.Id && s.PlayerId == u.Id))
                    .Select(u => u.Id).ToListAsync(token);
                foreach (var seat in game.Seats.Where(s => s.Joined && invalid.Contains(s.PlayerId)))
                {
                    Detach(seat);
                    seat.Removed = seat.Excluded = true;
                }
            }
            return;
        }
        if (room.Phase == Phase.Question && room.PausedAt == null)
        {
            var at = room.Deadline;
            // Losing the last socket is not a submission. A draft is graded only at closure.
            if (game.AllAnswered(now))
            {
                var grace = game.Seats.Where(s => s.Joined && !s.Confirmed)
                    .Select(s => s.LeftAt?.AddSeconds(LiveSeat.ReconnectSeconds)).Max();
                var ready = grace > room.OpenedAt ? grace.Value : now;
                if (at == null || ready < at) at = ready;
            }
            if (at <= now) await CloseAsync(game, at.Value, token);
        }
        if (room.PausedAt?.AddMinutes(5) <= now)
            await EndAsync(game, room.PausedAt.Value.AddMinutes(5), "host-timeout", token);
    }
}
