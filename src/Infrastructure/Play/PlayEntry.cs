using Application.Quizzes.Editor;
using Application.Quizzes.Play;
using Domain.Quizzes;
using Domain.Quizzes.Editor;
using Domain.Quizzes.Play;
using Infrastructure.Editor;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Play;

public sealed class PlayEntry(ApplicationDbContext db, PlayRuns runs) : IPlayEntry
{
    internal async Task<(PlayRun Run, QuizVersion Version)> FindAsync(Guid id, bool catalog, Player player,
        Guid? key, CancellationToken token)
    {
        var quizId = catalog ? new QuizId(id) : await db.PlayRuns.Where(r => r.Id == id && !r.Catalog && !r.Live)
            .Select(r => r.QuizId).SingleOrDefaultAsync(token) ?? throw EditorException.Missing();
        var quiz = await runs.LockAsync(quizId, false, token);
        QuizVersion version;
        PlayRun run;
        if (catalog)
        {
            version = await runs.CurrentAsync(quizId, token);
            if (quiz.IsHidden || version.Visibility == "private") throw EditorException.Missing();
            run = await db.PlayRuns.FindAsync([version.Id], token) ?? throw EditorException.Missing();
        }
        else
        {
            run = await db.PlayRuns.FromSqlInterpolated($"SELECT * FROM play_runs WHERE id = {id} FOR SHARE")
                .SingleAsync(token);
            if (key == null || run.Key != key || run.ClosesAt <= runs.Now) throw EditorException.Missing();
            if (!run.Rules.AllowGuests && player.Guest) throw new EditorException(401, "Sign in to join.");
            version = await db.QuizVersions.SingleAsync(v => v.Id == run.VersionId, token);
        }
        return (run, version);
    }

    internal static IQueryable<Poll> AvailablePolls(ApplicationDbContext db, PlayRun run, Player player, DateTime now)
        => db.Polls.Where(p => run.Polls.Contains(p.Id) && !(p.ClosesAt <= now) &&
            !db.Participations.Any(m => m.PollId == p.Id && m.PlayerId == player.Id));

    internal async Task<Dictionary<Guid, Guid>> AvailableAsync(PlayRun run, Player player, CancellationToken token)
    {
        if (run.Polls.Length == 0) return [];
        return await AvailablePolls(db, run, player, runs.Now)
            .ToDictionaryAsync(p => p.QuestionId, p => p.Id, token);
    }

    public async Task<object> RulesAsync(Player player, Guid? quiz, JoinRun? input, CancellationToken token)
    {
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var id = quiz.GetValueOrDefault();
        Guid? key = null;
        if (input != null)
        {
            var code = input.Code;
            var invitation = await db.PlayRuns.AsNoTracking().Where(r => !r.Catalog && !r.Live && r.ClosesAt > runs.Now &&
                (code != null ? r.Code == code : r.Key == input.Key)).Select(r => new { r.Id, r.Key })
                .SingleOrDefaultAsync(token) ?? throw EditorException.Missing();
            id = invitation.Id;
            key = invitation.Key;
        }
        var (run, v) = await FindAsync(id, quiz.HasValue, player, key, token);
        var active = await db.Attempts.Where(a => a.Scope == run.Scope && a.PlayerId == player.Id && a.FinishedAt == null)
            .Select(a => new { a.Id, a.DeviceId, a.Epoch }).SingleOrDefaultAsync(token);
        var p = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Scope == run.Scope &&
            p.PlayerId == player.Id && p.Variant == v.Variant, token);
        var doc = run.Rules.Apply(DocumentCodec.Published(v));
        var available = await AvailableAsync(run, player, token);
        var questions = doc.Questions!.Where(q => q.Type != "poll" || available.ContainsKey(q.Id)).ToArray();
        var remaining = run.Rules.Limit + (p?.Extra ?? 0) - (p?.Started ?? 0);
        await tx.CommitAsync(token);
        return new
        {
            runId = run.Id, key, versionId = v.Id, v.Title, v.Description, v.MaxPoints, run.ClosesAt, run.Rules,
            questionCount = questions.Length, doc.Defaults!.TotalSeconds,
            timers = run.Rules.Free ? null : questions.Select(q => q.Time(doc.Defaults)).ToArray(),
            durationSeconds = run.Rules.Free ? (doc.Defaults.TotalSeconds > 0 ? doc.Defaults.TotalSeconds : (long?)null)
                : (doc with { Questions = questions }).Duration(),
            polls = questions.Where(q => q.Type == "poll").Select(q => new { q.Id, q.Anonymous, q.SingleChoice }),
            remaining = remaining.HasValue ? Math.Max(0, remaining.Value) : (int?)null,
            active = active == null ? null : new { active.Id, active.Epoch, sameDevice = active.DeviceId == player.Device },
            votingClosed = questions.Length == 0
        };
    }
}
