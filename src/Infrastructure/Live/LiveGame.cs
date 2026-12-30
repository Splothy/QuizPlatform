using Application.Quizzes.Editor;
using Application.Quizzes.Live;
using Application.Quizzes.Play;
using Domain.Administration;
using Domain.Quizzes;
using Domain.Quizzes.Live;
using Domain.Quizzes.Play;
using Infrastructure.Administration;
using Infrastructure.Editor;
using Infrastructure.Persistence;
using Infrastructure.Play;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Live;

public sealed partial class LiveGame(ApplicationDbContext db, PlayRuns runs, Attempts attempts,
    ILiveEvents events, LiveSignal signal, LiveContentCache cache, LiveStandingsCache standings,
    TimeProvider clock, AdminAudit audit, MediaLibrary media) : ILiveGame
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private readonly List<string> disconnected = [];

    public Task<bool> IsLiveAsync(Guid id, CancellationToken token)
        => db.LiveRooms.AnyAsync(r => r.Id == id, token);

    public async Task<object> CreateAsync(Guid id, Player host, CreateRun input, bool check, CancellationToken token)
    {
        if (host.Guest || input.Live == null || input.ClosesAt != null) throw EditorException.Invalid("Invalid live options.");
        var settings = input.Live;
        var options = input.Rules ?? new PlayRules(Game: true, Reveal: "question");
        if (options.Overrides?.TotalSeconds != null) throw EditorException.Invalid("Invalid live options.");
        var rules = PlayRuns.Validate(options with { Limit = 1, Free = false, AllowFinish = false }, false);
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var quiz = await runs.LockAsync(new QuizId(id), true, token);
        var version = await runs.CurrentAsync(quiz.Id, token);
        if (input.VersionId.HasValue && input.VersionId != version.Id)
            throw EditorException.Conflict("Publication changed. Read the rules again.");
        var warnings = PlayRuns.Warnings(rules, version);
        if (rules.Reveal != "question" && version.MaxPoints > 0 && (rules.ShowBoard || settings.TopFive))
            warnings = [.. warnings, "ranking-may-reveal-answer"];
        if (check) return new { rules, warnings, version.Id };
        var doc = rules.Apply(DocumentCodec.Published(version));
        await runs.StorageCheckAsync(doc, token);
        // Serialize only lobby allocation. A unique partial index also protects the host slot.
        var limits = await db.PlatformSettings.FromSqlRaw("SELECT * FROM platform_settings FOR UPDATE")
            .AsNoTracking().SingleAsync(token);
        var active = db.LiveRooms.Where(r => r.EndedAt == null);
        if (await active.AnyAsync(r => r.HostId == host.Id, token)) throw EditorException.Conflict("Host already has a game.");
        if (await active.CountAsync(token) >= limits.ConcurrentGames) throw EditorException.Conflict("Live game limit reached.");
        var capacity = await db.Users.Where(u => u.Id == host.Id).Select(u => u.PlayerLimit).SingleAsync(token)
            ?? limits.PlayerLimit;
        var polls = doc.Questions!.Where(q => q.Type == "poll").Select(q => runs.NewPoll(quiz.Id, q))
            .ToDictionary(p => p.QuestionId, p => p.Id);
        var now = Now;
        var run = new PlayRun
        {
            Live = true, QuizId = quiz.Id, VersionId = version.Id, Rules = rules, CreatedAt = now,
            Code = await runs.ReserveAsync(DateTime.MaxValue, token), Key = Guid.NewGuid(),
            RetentionDays = limits.DetailRetentionDays, Polls = polls.Values.ToArray()
        };
        var room = new LiveRoom
        {
            Id = run.Id, HostId = host.Id, HostDevice = host.Device, LateJoin = settings.LateJoin,
            Individual = settings.Individual, TopFive = settings.TopFive, Capacity = capacity,
            Layout = AttemptSession.Initialize(doc, polls), HostLeft = now, EmptySince = now
        };
        room.Schedule([], now);
        version.Retained = true;
        db.PlayRuns.Add(run);
        db.LiveRooms.Add(room);
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
        signal.Wake();
        return new { run = new { run.Id, run.Code, run.Key, run.Live, run.VersionId, rules, room.Revision, room.Capacity }, warnings };
    }

    private sealed class QueuedJoin(Guid room, Player player, JoinRun input, CancellationToken token)
        : QueuedWrite<object>(token)
    {
        public Guid Room => room;
        public Player Player => player;
        public JoinRun Input => input;
    }

    public async Task<object?> JoinAsync(Player player, JoinRun input, CancellationToken token)
    {
        var code = input.Code;
        var id = await db.PlayRuns.Where(r => r.Live && r.ClosesAt == null &&
            (code != null ? r.Code == code : r.Key == input.Key)).Select(r => (Guid?)r.Id).SingleOrDefaultAsync(token);
        if (id == null) return null;
        return await signal.BatchAsync<QueuedJoin, object>(id.Value, new(id.Value, player, input, token), JoinBatchAsync);
    }

    private async Task JoinBatchAsync(List<QueuedJoin> batch)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        await using var tx = await BeginWriteAsync(batch[0].Room, token);
        var players = batch.Select(j => j.Player.Id).Distinct().ToArray();
        var game = await LoadAsync(batch[0].Room, token, presence: players);
        var room = game.Room;
        if (room.Phase != Phase.Lobby && db.ChangeTracker.HasChanges())
        {
            await CommitAsync(game, token);
            if (!room.Active) throw EditorException.Missing();
            throw EditorException.Conflict("Game advanced. Retry joining.");
        }
        if (!room.Active) throw EditorException.Missing();
        await runs.LockAsync(game.Run.QuizId, false, token);
        var accounts = batch.Select(j => j.Player.BlockedAccount).OfType<Guid>().Distinct().ToArray();
        HashSet<Guid> blocked = accounts.Length == 0 ? [] : await db.Users
            .Where(u => accounts.Contains(u.Id) && u.BlockedUntil > Now).Select(u => u.Id).ToHashSetAsync(token);
        var ids = batch.Where(j => j.Input.Avatar is { Length: <= 10 })
            .SelectMany(j => j.Input.Avatar!).Distinct().ToArray();
        List<AvatarItem> items = ids.Length == 0 ? [] : await db.AvatarItems.AsNoTracking()
            .Where(a => a.Enabled && ids.Contains(a.Id)).ToListAsync(token);
        var polls = game.Doc.Questions!.Where(q => q.Anonymous).Select(q => q.Id).ToArray();
        var results = new object[batch.Count];
        for (var i = 0; i < batch.Count; i++)
        {
            try
            {
                var seat = JoinSeat(game, batch[i].Player, batch[i].Input, blocked, items);
                results[i] = new { runId = room.Id, live = true, seatId = seat.Id, room.Revision,
                    game.Run.Rules, anonymousPolls = polls };
            }
            catch (EditorException error) { results[i] = error; }
        }
        await CommitAsync(game, token);
        for (var i = 0; i < batch.Count; i++)
        {
            if (results[i] is EditorException error) batch[i].Completion.SetException(error);
            else batch[i].Completion.SetResult(results[i]);
        }
    }

    private LiveSeat JoinSeat(LiveRound game, Player player, JoinRun input, HashSet<Guid> blocked,
        List<AvatarItem> available)
    {
        var room = game.Room;
        // Check each invitation again after the lock, including codes rotated while waiting.
        if (input.Code != null ? game.Run.Code != input.Code : game.Run.Key != input.Key)
            throw EditorException.Missing();
        if (player.BlockedAccount is Guid previous && blocked.Contains(previous))
            throw new EditorException(403, "Cannot join another game while blocked.");
        if (player.Guest && !game.Run.Rules.AllowGuests) throw new EditorException(401, "Sign in to join.");
        if (player.Id == room.HostId) throw EditorException.Conflict("Host cannot join as a player.");
        var seat = game.Seats.SingleOrDefault(s => s.PlayerId == player.Id);
        var newcomer = seat == null;
        if (seat?.Blocked == true) throw new EditorException(403, "Removed from this game.");
        if (seat == null || !seat.Joined)
        {
            if (room.Phase != Phase.Lobby && !room.LateJoin) throw EditorException.Conflict("Joining is closed.");
            if (game.Total >= room.Capacity) throw EditorException.Conflict("Room is full.");
        }
        var name = seat != null && string.IsNullOrWhiteSpace(input.Name) ? seat.Name : player.DisplayName(input.Name);
        // PostgreSQL cannot store a NUL. Reject only this participant before the shared write.
        if (name.Contains('\0')) throw EditorException.Invalid("Invalid player name.");
        var avatar = input.Avatar ?? [];
        if (avatar.Length > 10) throw EditorException.Invalid("Too many avatar items.");
        var items = available.Where(a => avatar.Contains(a.Id)).ToArray();
        if (items.Length != avatar.Length || items.Count(a => a.Kind == "character") > 1)
            throw EditorException.Invalid("Invalid avatar selection.");
        if (seat == null)
        {
            seat = new LiveSeat
            {
                PlayerId = player.Id, Guest = player.Guest, RunId = room.Id, JoinedAt = Now,
                FirstQuestion = room.Phase == Phase.Question ? room.Position : room.Position + 1,
                Name = name, PrivateName = player.Guest ? name : player.PrivateName, ReachedAt = Now
            };
            db.LiveSeats.Add(seat);
            game.Seats.Add(seat);
        }
        if (seat.Connection != null && seat.DeviceId != player.Device) Detach(seat);
        seat.DeviceId = player.Device;
        if (seat.Connection == null && (seat.Removed || seat.LeftAt == null)) seat.LeftAt = Now;
        if (seat.FirstQuestion == game.Layout.Length)
            seat.FirstQuestion = room.Phase == Phase.Question ? room.Position : room.Position + 1;
        seat.Excluded = seat.Removed = false;
        if (room.Phase == Phase.Lobby || newcomer)
        {
            seat.Name = name;
            if (input.Avatar != null) seat.Avatar = items.Select(i => i.AssetKey).ToArray();
        }
        return seat;
    }

    private void Detach(LiveSeat seat)
    {
        if (seat.Connection != null) disconnected.Add(seat.Connection);
        seat.Disconnect(Now);
    }

    private async Task<LiveRoom> LockRoomAsync(Guid id, CancellationToken token)
        => await db.LiveRooms.FromSqlInterpolated($"SELECT * FROM live_rooms WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(token) ?? throw EditorException.Missing();

    // Writes lock the room first. Reads can share a consistent snapshot until a deadline is due.
    private async Task<LiveRound> LoadAsync(Guid id, CancellationToken token, DateTime? arrival = null,
        LiveRoom? snapshot = null, Guid? sender = null, Guid? viewer = null, bool roster = false,
        LiveRoom? locked = null, Guid[]? senders = null, Guid[]? presence = null,
        bool restarting = false, Dictionary<string, DateTime>? lost = null)
    {
        var room = snapshot ?? locked ?? await LockRoomAsync(id, token);
        var cached = room.Active ? cache.Get(id) : null;
        var cachedVersion = cached?.VersionId;
        var at = arrival ?? Now;
        var members = db.LiveSeats.Where(s => s.RunId == id);
        var runs = from r in db.PlayRuns
                   join v in db.QuizVersions on r.VersionId equals v.Id
                   join q in db.Quizzes on r.QuizId equals q.Id
                   join u in db.Users on room.HostId equals u.Id
                   where r.Id == id && v.Payload != null
                   select new { Run = r, v.Title, v.MaxPoints, v.Variant,
                       Payload = v.Id == cachedVersion ? null : v.Payload, q.DeletedAt, q.IsBlocked,
                       HostDeleted = u.DeletedAt, u.BlockedUntil };

        // Read after FOR UPDATE so a writer that waited sees the preceding commit. Count the other
        // seats in one grouped scan and fetch only the sender's answer in the same round trip.
        var cutoff = at.AddSeconds(-LiveSeat.ReconnectSeconds);
        var active = members.Where(s => !s.Removed && !s.Blocked);
        var counts = active.GroupBy(s => s.RunId).Select(group => new
        {
            RunId = group.Key, Total = group.Count() - 1,
            Confirmed = group.Count(s => s.PlayerId != sender && s.Confirmed),
            Waiting = group.Count(s => s.PlayerId != sender && !s.Confirmed && (s.LeftAt == null || s.LeftAt > cutoff))
        });
        var answer = sender.HasValue && room.Phase == Phase.Question && !(room.NextCheck <= at)
            ? await (from info in runs
                     join seat in active.Where(s => s.PlayerId == sender) on info.Run.Id equals seat.RunId
                     join stats in counts on info.Run.Id equals stats.RunId
                     select new { Info = info, Seat = seat, stats.Total, stats.Confirmed, stats.Waiting })
                .SingleOrDefaultAsync(token) ?? throw EditorException.Missing()
            : null;
        var row = answer?.Info ?? await runs.SingleOrDefaultAsync(token);
        if (row == null || row.Run.DetailsUntil <= Now) throw EditorException.Missing();
        var content = cached != null && row.Run.VersionId == cached.VersionId ? cached :
            cache.Decode(id, row.Run.VersionId, row.Payload!, room.Layout, room.Active, row.Run.Rules);
        var version = new LiveVersion(row.Title, row.MaxPoints, row.Variant);
        // An overdue transition or unavailable lobby still needs the full roster for Tick/End.
        if (presence != null && room.Active && !(room.NextCheck <= at) && !(row.DeletedAt <= at.AddDays(-1)) &&
            (room.Phase != Phase.Lobby || !(row.IsBlocked || row.DeletedAt != null ||
                row.HostDeleted != null || row.BlockedUntil > at)))
        {
            var selected = await members.Where(s => presence.Contains(s.PlayerId)).ToListAsync(token);
            var lobby = room.Phase == Phase.Lobby;
            var rest = await active.Where(s => !presence.Contains(s.PlayerId)).GroupBy(s => s.RunId)
                .Select(g => new
                {
                    Total = g.Count(), Confirmed = g.Count(s => s.Confirmed),
                    Connected = g.Count(s => s.Connection != null),
                    LeftAt = g.Min(s => s.Connection == null && (lobby || !s.Confirmed && s.LeftAt > cutoff)
                        ? s.LeftAt : null)
                }).SingleOrDefaultAsync(token);
            return new LiveRound(room, row.Run, version, content, selected)
            {
                Others = (rest?.Total ?? 0, rest?.Confirmed ?? 0, false),
                OtherConnected = rest?.Connected ?? 0, OtherLeftAt = rest?.LeftAt
            };
        }
        if (senders != null && !(row.DeletedAt <= Now.AddDays(-1)))
        {
            var selected = await active.Where(s => senders.Contains(s.PlayerId)).ToListAsync(token);
            var rest = await active.Where(s => !senders.Contains(s.PlayerId)).GroupBy(s => s.RunId)
                .Select(g => new
                {
                    Total = g.Count(), Confirmed = g.Count(s => s.Confirmed),
                    Waiting = g.Count(s => !s.Confirmed && (s.LeftAt == null || s.LeftAt > cutoff))
                }).SingleOrDefaultAsync(token);
            return new LiveRound(room, row.Run, version, content, selected)
                { Others = (rest?.Total ?? 0, rest?.Confirmed ?? 0, rest?.Waiting > 0) };
        }
        if (answer != null && !(row.DeletedAt <= Now.AddDays(-1)))
            return new LiveRound(room, row.Run, version, content, [answer.Seat])
                { Others = (answer.Total, answer.Confirmed, answer.Waiting > 0) };

        if (snapshot != null)
        {
            // Keep other players' drafts and histories out of the read path.
            var review = room.Phase is Phase.Review or Phase.Board or Phase.Finished;
            var distribution = viewer == room.HostId && room.Phase is Phase.Review or Phase.Finished;
            if (!roster && room.Phase == Phase.Question && viewer != room.HostId)
                members = members.Where(s => s.PlayerId == viewer);
            members = members.Select(s => new LiveSeat
            {
                Id = s.Id, PlayerId = s.PlayerId, DeviceId = s.DeviceId, Guest = s.Guest, Name = s.Name,
                PrivateName = "", Avatar = s.Avatar, Connection = s.Connection, JoinedAt = s.JoinedAt,
                Removed = s.Removed, Blocked = s.Blocked, Excluded = s.Excluded, Points = s.Points,
                Correct = s.Correct, Wrong = s.Wrong, TimedMs = s.TimedMs, TimedCount = s.TimedCount,
                ReachedAt = s.ReachedAt, Confirmed = s.Confirmed, AttemptId = s.AttemptId,
                Pending = s.PlayerId == viewer ? s.Pending : null,
                History = distribution || review && s.PlayerId == viewer ? s.History : "[]"
            });
        }
        var seats = await members.OrderBy(s => s.JoinedAt).ToListAsync(token);
        var game = new LiveRound(room, row.Run, version, content, seats);
        if (snapshot != null)
        {
            if (row.DeletedAt <= Now.AddDays(-1)) throw EditorException.Missing();
            return game;
        }
        // Disconnect stale transports before grading an overdue question so a host timeout
        // starts at the recorded deadline, even when the process was offline at that time.
        if (room.Active && (restarting || lost != null))
            RestorePresence(game, at, restarting, lost);
        if (room.Active && row.DeletedAt <= Now.AddDays(-1))
            await EndAsync(game, Now, "deleted", token);
        else if (room.Phase == Phase.Lobby && (row.IsBlocked || row.DeletedAt != null || row.HostDeleted != null || row.BlockedUntil > Now))
            await EndAsync(game, Now, "unavailable", token);
        else if (room.Active) await TickAsync(game, arrival ?? Now, token);
        return game;
    }

    private async Task CommitAsync(LiveRound game, CancellationToken token, bool progress = false)
    {
        var room = game.Room;
        var before = room.NextCheck;
        if (!progress) room.Schedule(game.Seats, Now, game.OtherConnected, game.OtherLeftAt);
        // Keep the phase revision independent from joins, transport changes and drafts.
        var original = db.Entry(room).OriginalValues;
        var refresh = original.GetValue<long>(nameof(room.Revision)) != room.Revision ||
            original.GetValue<DateTime?>(nameof(room.PausedAt)) != room.PausedAt ||
            original.GetValue<bool>(nameof(room.LateJoin)) != room.LateJoin;
        var rotated = db.Entry(game.Run).Property(r => r.Key).IsModified;
        var confirmed = progress && game.Seats.Any(s => s.Confirmed && db.Entry(s).Property(p => p.Confirmed).IsModified);
        List<LobbySeat> updated = [];
        List<Guid> removed = [];
        var exclusionChanged = false;
        if (!progress && !refresh)
        {
            foreach (var entry in db.ChangeTracker.Entries<LiveSeat>())
            {
                var s = entry.Entity;
                exclusionChanged |= entry.Property(x => x.Excluded).IsModified;
                if (entry.State == EntityState.Deleted || entry.Property(x => x.Removed).IsModified && !s.Joined)
                    removed.Add(s.Id);
                else if (s.Joined && (entry.State == EntityState.Added || entry.Property(x => x.Removed).IsModified ||
                         entry.Property(x => x.Name).IsModified || entry.Property(x => x.Avatar).IsModified))
                    updated.Add(new(s.Id, s.Name, s.Avatar));
            }
        }
        // Capture the notification flags above before the first batch accepts tracked changes.
        var membership = updated.Count + removed.Count > 0 || exclusionChanged;
        var previous = original.GetValue<Phase>(nameof(room.Phase));
        var changedPhase = previous != room.Phase;
        LiveStandings? next = null;
        if (room.Phase == Phase.Finished && changedPhase)
        {
            next = LiveStandings.Create(game, game.Seats);
            await SaveResultsAsync(game, next.Places, token);
        }
        else
        {
            await db.SaveChangesAsync(token);
            if (room.Phase is Phase.Review or Phase.Board && (changedPhase || membership))
                next = await RoundStandingsAsync(game, previous, membership, token);
        }
        // Joins and moderation can change the order without advancing the phase revision.
        // Invalidate before commit, publish only after commit and before notifying clients.
        if (next != null || changedPhase && previous is Phase.Review or Phase.Board)
            standings.Remove(room.Id);
        await db.Database.CurrentTransaction!.CommitAsync(token);
        if (next != null) standings.Set(room.Id, next);
        if (room.NextCheck.HasValue && (before == null || room.NextCheck < before)) signal.Wake();
        foreach (var id in disconnected) events.Disconnect(id);
        disconnected.Clear();
        if (!room.Active)
        {
            cache.Remove(room.Id);
            await events.CompleteAsync(room.Id, room.Revision);
            return;
        }
        if (refresh || membership && room.Phase is Phase.Board or Phase.Review)
            await events.ChangedAsync(room.Id, room.Revision);
        else if (membership && room.Phase == Phase.Lobby)
            await events.LobbyAsync(room.Id, room.Revision, updated.ToArray(), removed.ToArray());
        else if (rotated && room.HostConnection != null)
            await events.ChangedAsync(room.Id, room.Revision, room.HostConnection);
        else if ((confirmed || membership) && room.Phase == Phase.Question && room.HostConnection != null)
            await events.ProgressAsync(room.Id, room.Revision, room.HostConnection, game.Answered, game.Total);
    }

    private async Task<LiveStandings> RoundStandingsAsync(LiveRound game, Phase previous, bool membership,
        CancellationToken token)
    {
        var room = game.Room;
        if (!membership && previous == Phase.Review && room.Phase == Phase.Board &&
            standings.Get(room.Id) is { Phase: Phase.Review } review && review.Revision == room.Revision - 1 &&
            review.VersionId == game.Run.VersionId)
            return review with { Revision = room.Revision, Phase = room.Phase };

        if (game.Others == null) return LiveStandings.Create(game, game.Seats);
        // A batch of late arrivals loaded only the affected seats. Read the ranking columns once.
        var seats = await db.LiveSeats.AsNoTracking().Where(s => s.RunId == room.Id && !s.Excluded)
            .Select(s => new LiveSeat
            {
                Id = s.Id, Name = s.Name, PrivateName = "", Avatar = s.Avatar, Points = s.Points,
                TimedCount = s.TimedCount, TimedMs = s.TimedMs, ReachedAt = s.ReachedAt, JoinedAt = s.JoinedAt
            }).ToListAsync(token);
        return LiveStandings.Create(game, seats);
    }

    private async Task<LiveSeat?> AuthorizeAsync(LiveRound game, Player player, CancellationToken token)
    {
        var room = game.Room;
        var id = player.Id;
        if (player.BlockedAccount is Guid blocked && room.Active && room.Phase != Phase.Lobby &&
            (blocked == room.HostId && room.HostDevice == player.Device ||
             game.Seats.Any(s => s.PlayerId == blocked && s.DeviceId == player.Device)) &&
            await db.Users.AnyAsync(u => u.Id == blocked && u.BlockedUntil > Now && u.DeletedAt == null, token))
            id = blocked;
        if (room.HostId == id) return null;
        return game.Seats.SingleOrDefault(s => s.PlayerId == id && s.DeviceId == player.Device && s.Joined)
            ?? throw EditorException.Missing();
    }

    public async Task<object> ExecuteAsync(LiveCommand command, CancellationToken token)
    {
        var received = Now;
        if (command.Action == LiveAction.Answer && command.Actor.BlockedAccount == null && command.Answer != null)
            return await signal.AnswerAsync(new QueuedAnswer(this, command, received, token));
        using var lease = await signal.EnterAsync(command.Id, token);
        return await ExecuteLockedAsync(command, received, token);
    }

    private async Task<object> ExecuteLockedAsync(LiveCommand command, DateTime received, CancellationToken token)
    {
        var (id, player, action, input, answer) = command;
        await using var tx = await BeginWriteAsync(id, token);
        var game = await LoadAsync(id, token, received,
            sender: action == LiveAction.Answer && player.BlockedAccount == null ? player.Id : null);
        var r = game.Room;
        if (r.Phase != Phase.Lobby && db.ChangeTracker.HasChanges())
        {
            await CommitAsync(game, token);
            throw EditorException.Conflict("Game advanced. Refresh state.");
        }
        var seat = action == LiveAction.Stop && player.Admin ? null : await AuthorizeAsync(game, player, token);
        if (action == LiveAction.Answer && answer != null && seat != null && input.Revision < r.Revision &&
            await ReplayedAsync(game, seat, answer, token))
            return new { accepted = true, replay = true, r.Revision, phase = r.Phase.ToString().ToLowerInvariant() };
        if (!r.Active || action != LiveAction.Stop && r.Revision != input.Revision)
            throw EditorException.Conflict("Game state changed.");
        if (seat != null && action != LiveAction.Answer) throw new EditorException(403, "Host only.");
        var now = received;
        var progress = false;
        if (action == LiveAction.Answer)
        {
            if (!await SubmitAsync(game, seat, answer, received, token))
                return new { accepted = true, replay = true, r.Revision };
            progress = !await CloseIfReadyAsync(game, now, token);
        }
        else if (action == LiveAction.Stop && player.Admin)
        {
            audit.Record("live.stop", id);
            await EndAsync(game, now, "stopped", token);
        }
        else
        {
            if (r.HostConnection == null || r.PausedAt != null) throw EditorException.Conflict("Connect the host first.");
            switch (action)
            {
                case LiveAction.Start when r.Phase == Phase.Lobby && game.Seats.Any(s => s.Joined && s.Connection != null):
                    game.Open(now);
                    game.Run.LiveStartedAt = now;
                    game.Run.PeakPlayers = game.Seats.Count(s => s.Joined && s.Connection != null);
                    break;
                case LiveAction.CloseQuestion when r.Phase == Phase.Question && input.QuestionId == game.Current.Id:
                    if (!input.Confirm) return new { confirmationRequired = true, unanswered = game.Total - game.Answered };
                    await CloseAsync(game, now, token);
                    break;
                case LiveAction.Next when r.Phase is Phase.Review or Phase.Board:
                    if (r.Phase == Phase.Review && r.TopFive && game.Version.MaxPoints > 0)
                    {
                        r.Phase = Phase.Board;
                        r.Revision++;
                    }
                    else
                    {
                        ArchiveRound(game);
                        game.Open(now);
                    }
                    break;
                case LiveAction.LateJoin when input.Enabled != null:
                    r.LateJoin = input.Enabled.Value;
                    break;
                case LiveAction.Rotate:
                    await ReleaseCodeAsync(game.Run, now, token);
                    game.Run.Code = await runs.ReserveAsync(DateTime.MaxValue, token);
                    game.Run.Key = Guid.NewGuid();
                    break;
                case LiveAction.Remove or LiveAction.Block or LiveAction.Unblock:
                    var target = game.Seats.SingleOrDefault(s => s.Id == input.SeatId) ?? throw EditorException.Missing();
                    if (action == LiveAction.Unblock) target.Blocked = false;
                    else
                    {
                        Detach(target);
                        target.Removed = true;
                        if (action == LiveAction.Block) target.Blocked = target.Excluded = true;
                    }
                    if (r.Phase == Phase.Question && game.AllAnswered(now)) await CloseAsync(game, now, token);
                    break;
                default: throw EditorException.Conflict("Invalid action for this phase.");
            }
        }
        await CommitAsync(game, token, progress);
        return new { accepted = true, r.Revision, phase = r.Phase.ToString().ToLowerInvariant() };
    }
}
