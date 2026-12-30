using Application.Quizzes.Editor;
using Application.Quizzes.Live;
using Application.Quizzes.Play;
using Domain.Quizzes.Live;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Live;

public sealed partial class LiveGame
{
    private async Task<LiveRound> ReadAsync(Guid id, Player player, CancellationToken token, bool roster = false)
    {
        await using (var snapshot = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, token))
        {
            var room = await db.LiveRooms.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, token)
                ?? throw EditorException.Missing();
            if (!(room.NextCheck <= Now) && !signal.Pending(id))
            {
                var view = await LoadAsync(id, token, snapshot: room, viewer: player.BlockedAccount ?? player.Id, roster: roster);
                await snapshot.CommitAsync(token);
                return view;
            }
        }
        using var lease = await signal.EnterAsync(id, token);
        await using var tx = await BeginWriteAsync(id, token);
        var game = await LoadAsync(id, token);
        if (db.ChangeTracker.HasChanges() || game.Room.NextCheck <= Now) await CommitAsync(game, token);
        return game;
    }

    public async Task<object> ViewAsync(Guid id, Player player, CancellationToken token, bool roster = false)
    {
        var snapshot = standings.Get(id);
        if (!roster && player.BlockedAccount == null && !signal.Pending(id))
        {
            if (snapshot != null)
            {
                if (await PlayerResultsAsync(id, player, snapshot, token) is { } result) return result;
            }
            else if (cache.Get(id) is { } content &&
                await PlayerQuestionAsync(id, player, content, token) is { } question)
                return LiveViews.Render(question, question.Seats[0], Now);
        }

        var game = await ReadAsync(id, player, token, roster);
        var seat = await AuthorizeAsync(game, player, token);
        if (roster)
        {
            if (seat != null) throw new EditorException(403, "Host only.");
            return game.Seats.Select(s => new { s.Id, s.Name, s.Avatar, s.Removed, s.Blocked, online = s.Connection != null });
        }
        var poll = seat == null && game.Room.Phase is Phase.Review or Phase.Finished && game.Current.PollId is Guid pollId
            ? await db.Polls.FindAsync([pollId], token) : null;
        if (snapshot != null && (game.Room.Phase != snapshot.Phase || game.Room.Revision != snapshot.Revision ||
            game.Run.VersionId != snapshot.VersionId || !ReferenceEquals(snapshot, standings.Get(id))))
            snapshot = null;
        return LiveViews.Render(game, seat, Now, poll, snapshot);
    }

    // Check access and read only this player's result in the same database snapshot.
    private async Task<object?> PlayerResultsAsync(Guid id, Player player, LiveStandings snapshot,
        CancellationToken token)
    {
        var view = await (from room in db.LiveRooms.AsNoTracking()
                          join run in db.PlayRuns on room.Id equals run.Id
                          join version in db.QuizVersions on run.VersionId equals version.Id
                          join quiz in db.Quizzes on run.QuizId equals quiz.Id
                          join seat in db.LiveSeats on room.Id equals seat.RunId
                          where room.Id == id && room.Phase == snapshot.Phase && room.Revision == snapshot.Revision
                              && run.VersionId == snapshot.VersionId && version.Payload != null
                              && seat.PlayerId == player.Id && seat.DeviceId == player.Device
                              && !seat.Removed && !seat.Blocked
                          select new
                          {
                              Run = run, version.Title, version.MaxPoints, version.Variant, quiz.DeletedAt,
                              Room = new LiveRoom
                              {
                                  Id = room.Id, Phase = room.Phase, Revision = room.Revision, Position = room.Position,
                                  NextCheck = room.NextCheck, Deadline = room.Deadline, PausedAt = room.PausedAt,
                                  LateJoin = room.LateJoin, Individual = room.Individual, Reason = room.Reason,
                                  EndedAt = room.EndedAt
                              },
                              Seat = new LiveSeat
                              {
                                  Id = seat.Id, Name = "", PrivateName = "", Points = seat.Points,
                                  Correct = seat.Correct, Wrong = seat.Wrong, AttemptId = seat.AttemptId,
                                  History = seat.History
                              }
                          }).SingleOrDefaultAsync(token);
        var now = Now;
        // A moderation action may have replaced the snapshot while the query was running.
        if (view == null || view.Room.NextCheck <= now || !ReferenceEquals(snapshot, standings.Get(id))) return null;
        if (view.Run.DetailsUntil <= now || view.DeletedAt <= now.AddDays(-1)) throw EditorException.Missing();
        return LiveViews.PlayerResults(view.Room, view.Run, new LiveVersion(view.Title, view.MaxPoints, view.Variant),
            view.Seat, now, snapshot);
    }

    // The busiest read is a player opening the current question. A single statement gives us
    // a consistent view without loading the room layout, previous answers or other players.
    private async Task<LiveRound?> PlayerQuestionAsync(Guid id, Player player, LiveContent content,
        CancellationToken token)
    {
        var view = await (from room in db.LiveRooms.AsNoTracking()
                          join run in db.PlayRuns on room.Id equals run.Id
                          join version in db.QuizVersions on run.VersionId equals version.Id
                          join quiz in db.Quizzes on run.QuizId equals quiz.Id
                          join seat in db.LiveSeats on room.Id equals seat.RunId
                          where room.Id == id && room.Phase == Phase.Question && room.EndedAt == null
                              && run.VersionId == content.VersionId && version.Payload != null
                              && seat.PlayerId == player.Id && seat.DeviceId == player.Device
                              && !seat.Removed && !seat.Blocked
                          select new
                          {
                              Run = run, version.Title, version.Variant, version.MaxPoints, quiz.DeletedAt,
                              room.NextCheck, room.Revision, room.Position, room.Deadline, room.PausedAt,
                              room.LateJoin, room.Individual, SeatId = seat.Id, seat.Pending
                          }).SingleOrDefaultAsync(token);
        var now = Now;
        if (view == null || view.NextCheck <= now) return null;
        if (view.Run.DetailsUntil <= now || view.DeletedAt <= now.AddDays(-1)) throw EditorException.Missing();
        var current = new LiveRoom
        {
            Id = id, Phase = Phase.Question, Revision = view.Revision, Position = view.Position,
            Deadline = view.Deadline, PausedAt = view.PausedAt, LateJoin = view.LateJoin, Individual = view.Individual
        };
        var viewer = new LiveSeat { Id = view.SeatId, Name = "", PrivateName = "", Pending = view.Pending };
        return new LiveRound(current, view.Run, new LiveVersion(view.Title, view.MaxPoints, view.Variant), content, [viewer]);
    }

    public async Task<AuthorizedImage> OpenImageAsync(Guid id, Player player, Guid asset, CancellationToken token)
    {
        // Each image request checks the current seat and question in one database snapshot.
        if (player.BlockedAccount == null && !signal.Pending(id) && cache.Get(id) is { } content)
        {
            var keys = media.VersionKeys(asset, content.VersionId);
            var state = await (from room in db.LiveRooms
                               join run in db.PlayRuns on room.Id equals run.Id
                               join quiz in db.Quizzes on run.QuizId equals quiz.Id
                               join version in db.QuizVersions on run.VersionId equals version.Id
                               where room.Id == id && room.EndedAt == null && room.Phase == Phase.Question
                                   && run.VersionId == content.VersionId && version.Payload != null
                               select new
                               {
                                   room.NextCheck, room.Position, room.Individual, quiz.DeletedAt, run.DetailsUntil,
                                   Key = keys.FirstOrDefault(),
                                   Host = room.HostId == player.Id,
                                   Joined = db.LiveSeats.Any(s => s.RunId == id && s.PlayerId == player.Id &&
                                       s.DeviceId == player.Device && !s.Removed && !s.Blocked)
                               }).SingleOrDefaultAsync(token);
            if (state != null && !(state.NextCheck <= Now))
            {
                if ((!state.Host && !state.Joined) || state.DeletedAt <= Now.AddDays(-1) || state.DetailsUntil <= Now)
                    throw EditorException.Missing();
                var questionId = content.Layout[state.Position].Id;
                var question = content.Document.Questions!.Single(q => q.Id == questionId);
                if (!LiveViews.CanRead(question, state.Host, state.Individual, asset)) throw EditorException.Missing();
                return media.ForPlay(asset, state.Key);
            }
        }

        // Deadlines and exceptional account states must go through the usual game transitions.
        var game = await ReadAsync(id, player, token);
        var host = await AuthorizeAsync(game, player, token) == null;
        var visible = game.Room.Phase == Phase.Question || host && game.Room.Phase is Phase.Review or Phase.Finished;
        if (!visible || !LiveViews.CanRead(game.Question, host, game.Room.Individual, asset))
            throw EditorException.Missing();
        return await media.OpenForVersionAsync(asset, game.Run.VersionId, token);
    }

    public async Task<LiveIdentity> TicketAsync(Guid id, Player player, Guid? session, CancellationToken token)
    {
        // A ticket needs only membership. ConnectAsync validates the seat and session again under the room lock.
        if (player.BlockedAccount == null && !signal.Pending(id))
        {
            var access = await db.LiveRooms.Where(r => r.Id == id).Select(r => new
            {
                r.NextCheck, r.EndedAt, Host = r.HostId == player.Id,
                Joined = db.LiveSeats.Any(s => s.RunId == id && s.PlayerId == player.Id &&
                    s.DeviceId == player.Device && !s.Removed && !s.Blocked)
            }).SingleOrDefaultAsync(token);
            if (access == null || !access.Host && !access.Joined) throw EditorException.Missing();
            if (access.EndedAt == null && !(access.NextCheck <= Now))
                return new LiveIdentity(id, player.Id, player.Device, session, access.Host, player.Guest);
        }
        var game = await ReadAsync(id, player, token);
        var seat = await AuthorizeAsync(game, player, token);
        if (!game.Room.Active) throw EditorException.Conflict("Game ended.");
        return new LiveIdentity(id, seat?.PlayerId ?? game.Room.HostId, player.Device, session, seat == null, seat?.Guest ?? false);
    }

    private sealed class Transport(LiveIdentity who, string connection, bool joining, CancellationToken token)
        : QueuedWrite<long>(token)
    {
        public LiveIdentity Who => who;
        public string Connection => connection;
        public bool Joining => joining;
    }

    public Task<long> ConnectAsync(LiveIdentity who, string connection, CancellationToken token)
        => TransportAsync(new Transport(who, connection, true, token));

    public Task LeaveAsync(LiveIdentity who, string connection, CancellationToken token)
        => TransportAsync(new Transport(who, connection, false, token));

    private async Task<long> TransportAsync(Transport item)
    {
        var who = item.Who;
        if (!who.Host)
            return await signal.BatchAsync<Transport, long>(who.RunId, item, TransportBatchAsync);

        // Host presence can pause or resume the round. Keep it ordered between player groups.
        using var lease = await signal.EnterAsync(who.RunId, item.Token);
        await TransportBatchAsync([item]);
        return await item.Completion.Task;
    }

    private async Task TransportBatchAsync(List<Transport> batch)
    {
        var at = Now;
        try { await ApplyTransportsAsync(batch); }
        catch (Exception e) when (e is not EditorException)
        {
            // A failed commit can also mean the server lost the acknowledgement. Reconcile
            // only these exact socket IDs, never a replacement belonging to the same player.
            foreach (var item in batch) signal.DeferDisconnect(item.Who.RunId, item.Connection, at);
            throw;
        }
    }

    private async Task ApplyTransportsAsync(List<Transport> batch)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        var id = batch[0].Who.RunId;
        await using var tx = await BeginWriteAsync(id, token);
        var locked = await LockRoomAsync(id, token);
        if (!locked.Active)
        {
            // A delayed disconnect after the final notification has nothing left to update.
            foreach (var item in batch)
            {
                if (item.Joining) item.Completion.SetException(EditorException.Missing());
                else item.Completion.SetResult(locked.Revision);
            }
            return;
        }
        var players = batch.Select(t => t.Who.PlayerId).Distinct().ToArray();
        var game = await LoadAsync(id, token, locked: locked, presence: batch[0].Who.Host ? null : players);
        var room = game.Room;
        var signedIn = batch.Where(t => t.Joining && !t.Who.Guest).Select(t => t.Who).ToArray();
        var allowed = signedIn.Length == 0 || !room.Active ? [] : await AllowedAsync(signedIn, room.Phase, token);
        var rejected = new List<Transport>();
        foreach (var item in batch)
        {
            var who = item.Who;
            var seat = game.Seats.SingleOrDefault(s => s.PlayerId == who.PlayerId && s.DeviceId == who.Device && s.Joined);
            if (!item.Joining)
            {
                if (!room.Active) continue;
                if (who.Host && room.HostConnection == item.Connection)
                {
                    game.Run.HostLosses = (game.Run.HostLosses ?? 0) + 1;
                    room.DisconnectHost(Now);
                }
                else if (seat?.Connection == item.Connection) seat.Disconnect(Now);
                continue;
            }
            if (!room.Active || item.Token.IsCancellationRequested ||
                (who.Host ? room.HostId != who.PlayerId : seat == null) ||
                !who.Guest && !allowed.Contains(who))
            {
                rejected.Add(item);
                continue;
            }
            if (who.Host)
            {
                if (room.HostConnection != null) disconnected.Add(room.HostConnection);
                room.HostDevice = who.Device;
                room.ConnectHost(item.Connection, Now);
            }
            else
            {
                if (seat!.Connection != null && seat.Connection != item.Connection) disconnected.Add(seat.Connection);
                if (seat.HasConnected && seat.Connection != item.Connection)
                    game.Run.Reconnects = (game.Run.Reconnects ?? 0) + 1;
                seat.HasConnected = true;
                seat.Connection = item.Connection;
                seat.LeftAt = null;
                if (room.StartedAt != null)
                    game.Run.PeakPlayers = Math.Max(game.Run.PeakPlayers ?? 0,
                        game.OtherConnected + game.Seats.Count(s => s.Joined && s.Connection != null));
            }
        }
        // A player's grace period can expire while an untimed question is paused.
        if (batch[0].Who.Host && room.Phase == Phase.Question && room.PausedAt == null && game.AllAnswered(Now))
            await CloseAsync(game, Now, token);
        if (db.ChangeTracker.HasChanges()) await CommitAsync(game, token);
        else await tx.CommitAsync(token);
        foreach (var item in rejected) item.Completion.SetException(EditorException.Missing());
        foreach (var item in batch) item.Completion.TrySetResult(room.Revision);
    }

    private async Task<HashSet<LiveIdentity>> AllowedAsync(LiveIdentity[] identities, Phase phase, CancellationToken token)
    {
        // Recheck the exact account/session pair under the room lock, even for a valid ticket.
        var users = identities.Select(i => i.PlayerId).Distinct().ToArray();
        var sessions = identities.Select(i => i.SessionId).OfType<Guid>().Distinct().ToArray();
        var now = Now;
        var rows = await (from u in db.Users
                          where users.Contains(u.Id) && u.DeletedAt == null
                          join s in db.Sessions.Where(s => sessions.Contains(s.Id) && !s.Pending && s.ExpiresAt > now)
                              on new { AccountId = u.Id, u.SecurityStamp } equals new { s.AccountId, s.SecurityStamp } into valid
                          from s in valid.DefaultIfEmpty()
                          select new { u.Id, Blocked = u.BlockedUntil > now, Session = (Guid?)s.Id }).ToListAsync(token);
        return identities.Where(i => rows.Any(row => row.Id == i.PlayerId &&
            (row.Blocked ? phase != Phase.Lobby : row.Session != null && row.Session == i.SessionId))).ToHashSet();
    }

    public async Task<TimeSpan> CheckAsync(bool restarting, CancellationToken token)
    {
        var now = Now;
        var ids = await db.LiveRooms.Where(r => r.EndedAt == null && (restarting || r.NextCheck <= now))
            .OrderBy(r => r.NextCheck).Select(r => r.Id).ToArrayAsync(token);
        foreach (var id in ids.Union(signal.PendingRooms))
        {
            using var lease = await signal.EnterAsync(id, token);
            await ReconcileAsync(id, restarting, token);
        }
        var next = await db.LiveRooms.Where(r => r.NextCheck != null).MinAsync(r => r.NextCheck, token);
        if (next == null) return TimeSpan.FromHours(1);
        var delay = next.Value - Now;
        return delay > TimeSpan.FromMilliseconds(50) ? delay : TimeSpan.FromMilliseconds(50);
    }
}
