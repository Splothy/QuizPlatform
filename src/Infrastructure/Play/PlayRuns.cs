using System.Security.Cryptography;
using Application.Common.Interfaces.Services;
using Application.Quizzes.Editor;
using Application.Quizzes.Play;
using Domain.Quizzes;
using Domain.Quizzes.Editor;
using Domain.Quizzes.Play;
using Infrastructure.Editor;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Play;

public sealed class PlayRuns(ApplicationDbContext db, ICurrentAccount actor, TimeProvider clock, DeadlineSignal deadlines) : IPlayRuns
{
    internal DateTime Now => clock.GetUtcNow().UtcDateTime;

    internal async Task<Quiz> LockAsync(QuizId id, bool owner, CancellationToken token)
    {
        var rows = owner
            ? db.Quizzes.FromSqlInterpolated($"SELECT * FROM quizzes WHERE id = {id.Value} FOR UPDATE")
            : db.Quizzes.FromSqlInterpolated($"SELECT * FROM quizzes WHERE id = {id.Value} FOR SHARE");
        var q = await rows.AsNoTracking().SingleOrDefaultAsync(token) ?? throw EditorException.Missing();
        if (q.DeletedAt != null || q.IsBlocked || q.IsDraft || owner && q.OwnerId != actor.Id ||
            !await db.Users.AnyAsync(u => u.Id == q.OwnerId && u.DeletedAt == null &&
                !(u.BlockQuizzes && u.BlockedUntil > Now), token)) throw EditorException.Missing();
        return q;
    }

    internal async Task<QuizVersion> CurrentAsync(QuizId id, CancellationToken token)
        => await db.QuizVersions.SingleOrDefaultAsync(v => v.QuizId == id &&
            db.QuizWorkspaces.Any(w => w.QuizId == id && w.PublishedId == v.Id), token)
            ?? throw EditorException.Missing();

    internal static PlayRules Validate(PlayRules rules, bool catalog)
    {
        if (rules.Limit <= 0 || rules.GraceMinutes is < 1 or > 525600 ||
            rules.Reveal is not ("question" or "finish" or "closed" or "never") ||
            rules.Overrides is { Seconds: < 0 } or { TotalSeconds: < 0 } ||
            rules.Free && rules.Overrides?.Seconds != null ||
            catalog && (rules.Reveal == "closed" || !rules.AllowGuests || rules.Overrides != null))
            throw EditorException.Invalid("Invalid attempt limit, access or answer visibility.");
        return rules.Free ? rules with { Game = false, Reveal = rules.Reveal == "question" ? "finish" : rules.Reveal } : rules;
    }

    internal static string[] Warnings(PlayRules rules, QuizVersion version)
    {
        var list = new List<string>();
        if (rules.AllowGuests) list.Add("guest-cookie-limit");
        if (version.AllowCopy) list.Add("copy-includes-keys");
        if (rules.Limit != 1 && rules.Reveal is "question" or "finish") list.Add("answers-before-retry");
        if (version.QuestionCount == 1 && version.MaxPoints > 0) list.Add("score-reveals-answer");
        return list.ToArray();
    }

    internal Poll NewPoll(QuizId quizId, Prompt q)
    {
        var poll = new Poll { QuizId = quizId, QuestionId = q.Id, Anonymous = q.Anonymous,
            Options = q.Options!.Select(o => o.Id).ToArray(), Counts = new int[q.Options!.Length] };
        db.Polls.Add(poll);
        return poll;
    }

    // Called inside the editor's publication transaction, before the old payload is released.
    internal async Task<PlayRun> PublishAsync(QuizVersion version, QuizDocument doc,
        QuizVersion? previous, CancellationToken token)
    {
        var old = previous == null ? null : await db.PlayRuns.FindAsync([previous.Id], token);
        var prior = old == null ? [] : await db.Polls.Where(p => old.Polls.Contains(p.Id)).ToListAsync(token);
        var previousQuestions = old == null ? [] : DocumentCodec.Published(previous!).Questions!;
        var ids = new List<Guid>();
        foreach (var question in doc.Questions!.Where(q => q.Type == "poll"))
        {
            var before = previousQuestions.FirstOrDefault(q => q.Id == question.Id && q.Type == "poll");
            var poll = prior.FirstOrDefault(p => p.QuestionId == question.Id);
            if (poll != null && before != null && before.Text == question.Text && before.Image == question.Image &&
                before.Anonymous == question.Anonymous && before.SingleChoice == question.SingleChoice &&
                before.Options!.SequenceEqual(question.Options!))
                ids.Add(poll.Id);
            else ids.Add(NewPoll(version.QuizId, question).Id);
        }
        foreach (var poll in prior.Where(p => !ids.Contains(p.Id) && !(p.ClosesAt <= Now))) poll.ClosesAt = Now;
        var run = new PlayRun
        {
            Id = version.Id, QuizId = version.QuizId, VersionId = version.Id, Catalog = true,
            Rules = old?.Rules ?? new PlayRules(Limit: null, Reveal: doc.Defaults!.ShowAnswers ? "finish" : "never"),
            Polls = ids.ToArray(), CreatedAt = Now
        };
        SetDuration(version, run.Rules, doc);
        db.PlayRuns.Add(run);
        return run;
    }

    private static void SetDuration(QuizVersion version, PlayRules rules, QuizDocument doc)
        => version.DurationSeconds = rules.Free && doc.Defaults!.TotalSeconds == 0 ? null : doc.Duration();

    internal async Task<string> ReserveAsync(DateTime close, CancellationToken token)
    {
        for (var i = 0; i < 20; i++)
        {
            var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6");
            if (await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO reserved_codes(code, release_at) VALUES ({code}, {(close == DateTime.MaxValue ? close : close.AddDays(1))})
                ON CONFLICT (code) DO UPDATE SET release_at = EXCLUDED.release_at
                WHERE reserved_codes.release_at <= {Now}
                """, token) == 1) return code;
        }
        throw EditorException.Conflict("No available invitation code. Retry later.");
    }

    private static object State(PlayRun r) => new { r.Id, r.VersionId, r.Rules, r.Code, r.Key,
        r.CreatedAt, r.ClosesAt, r.DetailsUntil, r.Polls };

    public async Task<object> ConfigureAsync(Guid id, CreateRun input, bool catalog, bool check,
        CancellationToken token)
    {
        var rules = Validate(input.Rules ?? throw EditorException.Invalid("Rules required."), catalog);
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var quiz = await LockAsync(new QuizId(id), true, token);
        var v = await CurrentAsync(quiz.Id, token);
        if (input.VersionId.HasValue && input.VersionId != v.Id)
            throw EditorException.Conflict("Publication changed. Read the rules again.");
        var settings = await db.PlatformSettings.AsNoTracking().SingleAsync(token);
        var close = input.ClosesAt?.UtcDateTime ?? Now.AddDays(30);
        if (!catalog && (close <= Now || input.ClosesAt.HasValue && close > Now.AddDays(settings.InvitationDays)))
            throw EditorException.Invalid("Invalid closing date.");
        var warnings = Warnings(rules, v);
        if (check) return new { rules, warnings, v.Id };
        var doc = DocumentCodec.Published(v);
        PlayRun run;
        if (catalog)
        {
            run = await db.PlayRuns.FindAsync([v.Id], token) ?? await PublishAsync(v, doc, null, token);
            run.Rules = rules;
            SetDuration(v, rules, doc);
        }
        else
        {
            await StorageCheckAsync(doc, token);
            run = new PlayRun
            {
                QuizId = quiz.Id, VersionId = v.Id, CreatedAt = Now, ClosesAt = close, Rules = rules,
                Code = await ReserveAsync(close, token), Key = Guid.NewGuid(),
                RetentionDays = settings.DetailRetentionDays,
                DetailsUntil = input.ClosesAt.HasValue ? close.AddDays(settings.DetailRetentionDays) : close,
                Polls = doc.Questions!.Where(q => q.Type == "poll").Select(q => NewPoll(quiz.Id, q).Id).ToArray()
            };
            db.PlayRuns.Add(run);
            v.Retained = true;
        }
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
        return new { run = State(run), warnings };
    }

    internal async Task StorageCheckAsync(QuizDocument doc, CancellationToken token)
    {
        if (doc.Assets().Length == 0) return;
        var month = Now.Year * 100 + Now.Month;
        if (await db.StorageUsage.AnyAsync(u => u.Id == month && u.Reads >= MediaLibrary.ReadBudget * 9 / 10, token))
            throw new EditorException(503, "Storage read budget reached.");
    }

    public async Task<object> ManageAsync(Guid id, RunAction action, CancellationToken token)
    {
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var run = await db.PlayRuns.FromSqlInterpolated($"SELECT * FROM play_runs WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(r => !r.Catalog && !r.Live, token) ?? throw EditorException.Missing();
        if (!await db.Quizzes.AnyAsync(q => q.Id == run.QuizId && q.OwnerId == actor.Id && q.DeletedAt == null, token)
            && !(actor.IsAdministrator && action == RunAction.Stop)) throw EditorException.Missing();
        if (action == RunAction.State) return State(run);
        if (run.ClosesAt <= Now && action != RunAction.Stop) throw EditorException.Conflict("Run already closed.");
        var now = Now;
        if (run.Code != null)
            await db.ReservedCodes.Where(c => c.Code == run.Code && c.ReleaseAt > now.AddDays(1))
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.ReleaseAt, now.AddDays(1)), token);
        if (action == RunAction.Rotate)
        {
            run.Code = await ReserveAsync(run.ClosesAt!.Value, token);
            run.Key = Guid.NewGuid();
        }
        else
        {
            if (run.ClosesAt > now)
            {
                run.ClosesAt = now;
                if (run.DetailsUntil > now.AddDays(run.RetentionDays)) run.DetailsUntil = now.AddDays(run.RetentionDays);
            }
            run.Key = null;
            run.Code = null;
            var active = db.Attempts.Where(a => a.RunId == id && a.FinishedAt == null);
            if (action == RunAction.Stop)
                await active.ExecuteUpdateAsync(s => s.SetProperty(a => a.Deadline, now).SetProperty(a => a.NextCheck, now), token);
            else await active.ExecuteUpdateAsync(s => s.SetProperty(a => a.NextCheck, now), token);
            await db.Attempts.Where(a => a.RunId == id && a.ExpiresAt > run.DetailsUntil)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.ExpiresAt, run.DetailsUntil), token);
        }
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
        deadlines.Wake();
        return State(run);
    }

    public async Task ScheduleAsync(Guid id, Guid questionId, DateTimeOffset? close, CancellationToken token)
    {
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var q = await LockAsync(new QuizId(id), true, token);
        var v = await CurrentAsync(q.Id, token);
        var run = await db.PlayRuns.SingleAsync(r => r.Id == v.Id, token);
        var poll = await db.Polls.SingleOrDefaultAsync(p => run.Polls.Contains(p.Id) && p.QuestionId == questionId, token)
            ?? throw EditorException.Missing();
        if (poll.ClosesAt <= Now) throw EditorException.Conflict("Poll already closed.");
        if (close?.UtcDateTime < Now) throw EditorException.Invalid("Use a future date or omit it to close now.");
        poll.ClosesAt = close?.UtcDateTime ?? Now;
        await db.SaveChangesAsync(token);
        await tx.CommitAsync(token);
    }

    public async Task GrantAsync(Guid id, Guid participant, int count, CancellationToken token)
    {
        var run = await db.PlayRuns.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id && !r.Catalog && !r.Live &&
            r.ClosesAt > Now && db.Quizzes.Any(q => q.Id == r.QuizId && q.OwnerId == actor.Id && q.DeletedAt == null), token)
            ?? throw EditorException.Missing();
        if (run.Rules.Limit is not int limit) throw EditorException.Conflict("Already unlimited.");
        var max = (long)int.MaxValue - limit - count;
        if (await db.Participants.Where(p => p.Scope == id && p.Id == participant && p.Extra <= max)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Extra, p => p.Extra + count), token) == 0)
            throw EditorException.Invalid("Participant or limit invalid.");
    }
}
