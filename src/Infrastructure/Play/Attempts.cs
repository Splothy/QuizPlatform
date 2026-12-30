using Application.Quizzes.Editor;
using Application.Quizzes.Play;
using Domain.Quizzes.Editor;
using Domain.Quizzes.Play;
using Infrastructure.Editor;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Play;

public sealed class Attempts(ApplicationDbContext db, PlayRuns runs, PlayEntry entry, DeadlineSignal deadlines) : IAttempts
{
    public async Task<object> StartAsync(StartAttempt command, CancellationToken token)
    {
        var (id, catalog, player, input) = command;
        if (player.Device == Guid.Empty) throw EditorException.Invalid("Check browser identity.");
        await using var tx = await db.Database.BeginTransactionAsync(token);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({id.ToString()}), hashtext({player.Id.ToString()}))", token);
        if (!player.Guest)
        {
            var user = await db.Users.FromSqlInterpolated($"""SELECT * FROM "AspNetUsers" WHERE id = {player.Id} FOR SHARE""")
                .AsNoTracking().SingleAsync(token);
            if (!Identity.SessionStore.Available(user, runs.Now)) throw EditorException.Missing();
        }
        var (run, v) = await entry.FindAsync(id, catalog, player, input.Key, token);
        if (v.Id != input.VersionId) throw EditorException.Conflict("Publication changed. Read the rules again.");
        var scope = run.Scope;
        var previous = await db.Attempts.FromSqlInterpolated($"""
            SELECT * FROM attempts WHERE scope = {scope} AND player_id = {player.Id}
            AND (finished_at IS NULL OR request_id = {input.RequestId}) FOR UPDATE
            """).OrderByDescending(a => a.RequestId == input.RequestId).FirstOrDefaultAsync(token);
        if (previous != null)
        {
            if (previous.DeviceId != player.Device || previous.TabId != input.TabId || previous.Epoch != 1)
                throw EditorException.Conflict("Continue on the original device or transfer the tab.");
            if (previous.FinishedAt != null) return new { attemptId = previous.Id, previous.FinishedAt };
            var oldRun = await db.PlayRuns.FindAsync([previous.RunId], token);
            var session = await SessionAsync(previous, oldRun!, token);
            if (session.Expire(runs.Now) is { } end)
                await CompleteAsync(previous, oldRun!, session, end, token);
            session.Save();
            await db.SaveChangesAsync(token);
            await tx.CommitAsync(token);
            return session.View(runs.Now);
        }
        var doc = run.Rules.Apply(DocumentCodec.Published(v));
        await runs.StorageCheckAsync(doc, token);
        var state = AttemptSession.Initialize(doc, await entry.AvailableAsync(run, player, token));
        var participant = await db.Participants.SingleOrDefaultAsync(p => p.Scope == scope &&
            p.PlayerId == player.Id && p.Variant == v.Variant, token);
        if (participant == null)
        {
            var name = player.DisplayName(input.Name, catalog);
            participant = new Participant
            {
                QuizId = v.QuizId, Scope = scope, PlayerId = player.Id, Variant = v.Variant,
                Guest = player.Guest, Name = name, PrivateName = player.Guest ? name : player.PrivateName,
                Graded = doc.Questions!.Count(q => q.Type != "poll"), Maximum = v.MaxPoints
            };
            db.Participants.Add(participant);
        }
        if (participant.Started >= (long?)run.Rules.Limit + participant.Extra)
            throw EditorException.Conflict("Attempt limit reached.");
        var now = runs.Now;
        if (run.ClosesAt <= now) throw EditorException.Conflict("Run closed.");
        participant.MarkActive(now);
        participant.Started++;
        var attempt = new Attempt
        {
            RunId = run.Id, ParticipantId = participant.Id, Scope = scope, PlayerId = player.Id, DeviceId = player.Device,
            TabId = input.TabId, RequestId = input.RequestId, Rules = run.Rules, State = state,
            Repeat = participant.Started > 1, StartedAt = now, LastSeen = now, QuestionStart = now,
            Deadline = doc.Defaults!.TotalSeconds > 0 ? now.AddSeconds(doc.Defaults.TotalSeconds) : null
        };
        v.Retained = true;
        db.Attempts.Add(attempt);
        var started = new AttemptSession(attempt, run, doc);
        started.Save();
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
        deadlines.Wake();
        return started.View(now);
    }

    private async Task<AttemptSession> SessionAsync(Attempt attempt, PlayRun run, CancellationToken token)
    {
        var version = await db.QuizVersions.FindAsync([run.VersionId], token) ?? throw EditorException.Missing();
        return new AttemptSession(attempt, run, attempt.Rules.Apply(DocumentCodec.Published(version)));
    }

    private async Task CompleteAsync(Attempt attempt, PlayRun run, AttemptSession session, DateTime end,
        CancellationToken token)
    {
        session.Grade(end);
        attempt.FinishedAt = end;
        attempt.ExpiresAt = run.DetailsUntil ?? end.AddDays(await db.PlatformSettings
            .Select(s => s.DetailRetentionDays).SingleAsync(token));
        var participant = await db.Participants.SingleAsync(p => p.Id == attempt.ParticipantId, token);
        var order = await db.Database.SqlQueryRaw<long>("SELECT nextval('finish_order') AS \"Value\"").SingleAsync(token);
        participant.Record(attempt, end, order);
        if (run.Catalog && !participant.Guest && participant.Maximum > 0 &&
            participant.FinishOrder != order && end > runs.Now - CatalogRetry.Lifetime)
            db.CatalogRetries.Add(new CatalogRetry(order, participant.Id, end, attempt.Points,
                (end - attempt.StartedAt).Ticks));
    }

    internal sealed record Votes(Poll Poll, HashSet<Guid> Voters);

    internal async Task<Votes> LockVotesAsync(Guid pollId, Guid[] players, CancellationToken token)
    {
        var poll = await db.Polls.FromSqlInterpolated($"SELECT * FROM polls WHERE id = {pollId} FOR UPDATE")
            .SingleAsync(token);
        var voters = await db.Participations.Where(m => m.PollId == pollId && players.Contains(m.PlayerId))
            .Select(m => m.PlayerId).ToHashSetAsync(token);
        return new Votes(poll, voters);
    }

    internal void Vote(Votes votes, Guid playerId, Guid[] selected)
    {
        var poll = votes.Poll;
        if (poll.ClosesAt <= runs.Now || !votes.Voters.Add(playerId))
            throw EditorException.Conflict("Poll closed or vote already recorded.");
        db.Participations.Add(new Participation { PollId = poll.Id, PlayerId = playerId });
        foreach (var id in selected) poll.Counts[Array.IndexOf(poll.Options, id)]++;
    }

    public async Task<object> ApplyAsync(PlayAction command, CancellationToken token)
        => await ExecuteAsync(command.AttemptId, command, token);

    internal Task<object> SettleAsync(Guid id, CancellationToken token) => ExecuteAsync(id, null, token);

    private async Task<object> ExecuteAsync(Guid id, PlayAction? command, CancellationToken token)
    {
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var attempt = await db.Attempts.FromSqlInterpolated($"SELECT * FROM attempts WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(token) ?? throw EditorException.Missing();
        var run = await db.PlayRuns.FindAsync([attempt.RunId], token) ?? throw EditorException.Missing();
        var now = runs.Now;
        var kind = command?.Kind ?? ActionKind.Expire;
        if (command != null)
        {
            var player = command.Player;
            if (attempt.PlayerId != player.Id && !(player.BlockedAccount == attempt.PlayerId &&
                attempt.FinishedAt == null && await db.Users.AnyAsync(u => u.Id == attempt.PlayerId &&
                    u.BlockedUntil > now && u.DeletedAt == null, token))) throw EditorException.Missing();
            if (attempt.DeviceId != player.Device) throw EditorException.Conflict("Use the original browser.");
            if (command.Tab.Id == Guid.Empty || command.Tab.Epoch != attempt.Epoch ||
                kind != ActionKind.TakeOver && command.Tab.Id != attempt.TabId)
                throw new AttemptTabConflict(attempt.Epoch);
            if (await db.Quizzes.AnyAsync(q => q.Id == run.QuizId && q.DeletedAt <= now.AddDays(-1), token))
                throw EditorException.Missing();
        }

        if (attempt.FinishedAt != null)
        {
            if (attempt.ExpiresAt <= now || kind == ActionKind.Media) throw EditorException.Missing();
            if (kind == ActionKind.Answer && !(await SessionAsync(attempt, run, token)).Entries.Any(e => e.RequestId == command!.Answer!.RequestId && e.Id == command.Answer.QuestionId))
                throw EditorException.Conflict("Attempt finished.");
            return new { attemptId = id, attempt.FinishedAt };
        }

        // The indexed next check already includes the current question timer. A normal heartbeat
        // only updates timestamps, without fetching the version or writing the JSON answer state.
        if (kind == ActionKind.Heartbeat && attempt.NextCheck > now)
        {
            var formerEnd = attempt.EndBy(run);
            attempt.LastSeen = now;
            if (attempt.Rules.Free) attempt.NextCheck = attempt.EndBy(run);
            // A question deadline may be just beyond the previous inactivity cutoff.
            else if (attempt.NextCheck == formerEnd) (await SessionAsync(attempt, run, token)).Schedule();
            await db.SaveChangesAsync(token);
            await tx.CommitAsync(token);
            return new { serverNow = now, attempt.Epoch, deadlineUtc = attempt.TestDeadline(run), disconnectAt = attempt.LastSeen.AddMinutes(15) };
        }

        var session = await SessionAsync(attempt, run, token);
        var oldPosition = attempt.Position;
        var priorCheck = attempt.NextCheck;
        var end = session.Expire(now);
        if (end == null && !attempt.Rules.Free && session.Current.PollId.HasValue)
        {
            var closed = await db.Polls.Where(p => run.Polls.Contains(p.Id) && p.ClosesAt <= now)
                .Select(p => p.Id).ToListAsync(token);
            while (session.Current.PollId is Guid current && closed.Contains(current))
            {
                if (session.Last) { end = now; break; }
                session.Advance(now);
            }
        }
        if (end != null || kind == ActionKind.Expire || oldPosition != attempt.Position)
        {
            if (end != null) await CompleteAsync(attempt, run, session, end.Value, token);
            if (end != null || oldPosition != attempt.Position || attempt.NextCheck <= now)
            {
                session.Save();
                await db.SaveChangesAsync(token);
            }
            await tx.CommitAsync(token);
            if (attempt.NextCheck < priorCheck) deadlines.Wake();
            if (kind == ActionKind.Media) throw EditorException.Missing();
            if (kind == ActionKind.Answer) throw EditorException.Conflict("Answer deadline passed.");
            return session.View(now);
        }

        var action = command!;
        if (kind == ActionKind.Media)
        {
            if (!session.ContainsMedia(action.Target!.Value)) throw EditorException.Missing();
            return run.VersionId;
        }
        attempt.LastSeen = now;
        Guid? feedback = null;
        object? result = null;
        switch (kind)
        {
            case ActionKind.TakeOver:
                attempt.TabId = action.Tab.Id;
                attempt.Epoch++;
                break;
            case ActionKind.Navigate:
                session.Navigate(action.Target!.Value, now);
                break;
            case ActionKind.Answer:
                var input = action.Answer!;
                feedback = input.QuestionId;
                var replay = session.Entries.FirstOrDefault(e => e.RequestId == input.RequestId);
                if (replay != null)
                {
                    if (replay.Id != input.QuestionId) throw EditorException.Conflict("Reused request ID.");
                    break;
                }
                session.Validate(input);
                if (session.Current.PollId is Guid poll)
                {
                    if (!input.Confirm) throw EditorException.Invalid("Confirm vote before submitting.");
                    var votes = await LockVotesAsync(poll, [attempt.PlayerId], token);
                    Vote(votes, attempt.PlayerId, input.Answer.Selected!);
                }
                session.Store(input, now);
                if (session.Current.Confirmed && !attempt.Rules.Free)
                {
                    if (session.Last) await CompleteAsync(attempt, run, session, now, token);
                    else session.Advance(now);
                }
                break;
            case ActionKind.Finish:
                var skipped = session.Entries.Select((e, i) => new { e.Id, number = i + 1, e.Answered })
                    .Where(e => !e.Answered).ToArray();
                if (skipped.Length > 0 && !action.Confirm)
                    result = new { confirmationRequired = true, skipped, serverNow = now, deadlineUtc = attempt.TestDeadline(run), disconnectAt = attempt.LastSeen.AddMinutes(15) };
                else await CompleteAsync(attempt, run, session, now, token);
                break;
            case ActionKind.Heartbeat:
                result = new { serverNow = now, attempt.Epoch, deadlineUtc = attempt.TestDeadline(run), disconnectAt = attempt.LastSeen.AddMinutes(15) };
                break;
        }
        session.Save();
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
        if (attempt.NextCheck < priorCheck) deadlines.Wake();
        return result ?? session.View(now, feedback);
    }
}
