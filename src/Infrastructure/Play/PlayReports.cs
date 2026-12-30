using Application.Administration;
using Application.Quizzes.Editor;
using Application.Quizzes.Play;
using Domain.Quizzes;
using Domain.Quizzes.Editor;
using Domain.Quizzes.Play;
using Infrastructure.Administration;
using Infrastructure.Editor;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Play;

public sealed class PlayReports(ApplicationDbContext db, TimeProvider clock, Attempts attempts, PublicationAccess access) : IPlayReports
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private IQueryable<bool> ReportAccess(QuizId quiz, Player player)
        => db.Quizzes.Where(q => q.Id == quiz && !(q.DeletedAt <= Now.AddDays(-1)))
            .Select(q => player.Admin || !player.Guest && q.OwnerId == player.Id);

    private async Task<bool> PrivilegedAsync(QuizId quiz, Player player, CancellationToken token)
        => await ReportAccess(quiz, player).Select(allowed => (bool?)allowed)
            .SingleOrDefaultAsync(token) ?? throw EditorException.Missing();

    private sealed class Rank
    {
        public Guid Player { get; init; }
        public long Place { get; init; }
        public string Name { get; init; } = "";
        public long Points { get; init; }
        public long Maximum { get; init; }
        public long Duration { get; init; }
        public long? AverageMs { get; init; }
        public int Variant { get; init; }
    }

    // A live run has one result per player and the final order is already persisted.
    private IQueryable<Rank> LiveRanking(Guid scope) => db.Participants
        .Where(p => p.Scope == scope && p.Completed > 0 && p.Maximum > 0 && p.LivePlace > 0)
        .Select(p => new Rank
        {
            Player = p.PlayerId, Place = p.LivePlace!.Value, Name = p.Name, Points = p.Points,
            Maximum = p.Maximum, Duration = p.DurationTicks, AverageMs = p.LiveAverageMs, Variant = p.Variant
        });

    // Rank only the best record per player. Catalogue comparisons span variants with different maxima.
    private IQueryable<Rank> Ranking(Guid scope, bool catalog, DateTime cutoff) => db.Database.SqlQuery<Rank>($"""
        WITH candidates AS (
            SELECT player_id, name, maximum, graded, variant, live_place, live_average_ms,
                   points, duration_ticks, best_at, finish_order
            FROM participants WHERE scope = {scope} AND completed > 0 AND maximum > 0
                AND (live_place IS NULL OR live_place > 0)
                AND (NOT {catalog} OR (NOT guest AND best_at > {cutoff}))
            UNION ALL
            SELECT p.player_id, p.name, p.maximum, p.graded, p.variant, NULL, NULL,
                   r.points, r.duration_ticks, r.finished_at, r.finish_order
            FROM participants p JOIN catalog_retries r ON r.participant_id = p.id
            WHERE {catalog} AND p.scope = {scope} AND NOT p.guest AND p.maximum > 0
                AND p.best_at <= {cutoff} AND r.finished_at > {cutoff}
        ), scores AS (
            SELECT *, points::numeric(60,32) / maximum AS fraction,
                duration_ticks::numeric(60,32) / CASE WHEN {catalog} THEN graded ELSE 1 END AS elapsed
            FROM candidates
        ), best AS (
            SELECT DISTINCT ON (player_id) * FROM scores
            ORDER BY player_id, fraction DESC, elapsed, best_at, finish_order
        )
        SELECT player_id AS player, name AS name, points AS points, maximum AS maximum,
            duration_ticks AS duration, variant AS variant,
            CASE WHEN live_place IS NOT NULL THEN live_average_ms
                 ELSE duration_ticks / 10000 / graded END AS average_ms,
            row_number() OVER (ORDER BY live_place, fraction DESC, elapsed, best_at, finish_order) AS place
        FROM best
        """);

    public async Task<object> BoardAsync(Guid scope, bool catalog, Player player, ListOptions options,
        CancellationToken token)
    {
        var run = catalog ? await db.PlayRuns.AsNoTracking().SingleOrDefaultAsync(r => r.Catalog &&
                r.QuizId == new QuizId(scope) && db.QuizWorkspaces.Any(w => w.PublishedId == r.VersionId), token)
            : await db.PlayRuns.AsNoTracking().SingleOrDefaultAsync(r => !r.Catalog && r.Id == scope, token);
        if (run == null || run.Live && !run.Rules.ShowBoard) throw EditorException.Missing();
        var privileged = await PrivilegedAsync(run.QuizId, player, token);
        if (!privileged && (!run.Rules.ShowBoard || (catalog
            ? player.Guest || !await access.Visible(true).AnyAsync(v => v.Id == run.VersionId, token)
            : !await db.Participants.AnyAsync(p => p.Scope == scope && p.PlayerId == player.Id && p.Completed > 0 && p.LivePlace != 0, token))))
            throw EditorException.Missing();
        var ranking = run.Live ? LiveRanking(scope) : Ranking(scope, catalog, Now - CatalogRetry.Lifetime);
        return await ranking.OrderBy(x => x.Place).Select(x => new
        {
            x.Place, x.Name, x.Points, x.Maximum, x.Variant,
            percent = Math.Round(x.Points * 100m / x.Maximum, 2),
            durationMs = x.Duration / 10000, x.AverageMs
        }).PageAsync(options, token);
    }

    private async Task<bool> ClosedAsync(PlayRun run, CancellationToken token)
        => run.ClosesAt <= Now && !await db.Attempts.AnyAsync(a => a.RunId == run.Id && a.FinishedAt == null, token);

    private async Task<object[]> PollsAsync(PlayRun run, CancellationToken token)
    {
        if (run.Polls.Length == 0) return [];
        var closed = await ClosedAsync(run, token);
        var items = await db.Polls.AsNoTracking().Where(p => run.Polls.Contains(p.Id)).Select(p => new
        {
            Item = p, Total = db.Participations.Count(m => m.PollId == p.Id)
        }).ToListAsync(token);
        return items.Select(x =>
        {
            var p = x.Item;
            var ended = closed || p.ClosesAt <= Now;
            var show = !p.Anonymous || ended && x.Total >= 5;
            return (object)new
            {
                p.Id, p.QuestionId, p.Anonymous, p.ClosesAt, x.Total, ended,
                distribution = show ? p.Options.Select((id, i) => new { id, votes = p.Counts[i],
                    percent = x.Total == 0 ? 0 : Math.Round(100m * p.Counts[i] / x.Total, 2) }) : null
            };
        }).ToArray();
    }

    private sealed record ResponseCount(Guid Question, Guid? Choice, int Total, int Correct);

    private async Task<object> DistributionAsync(PlayRun run, int variant, QuizDocument? document,
        CancellationToken token)
    {
        var scope = run.Scope;
        // Expand each attempt once. Aggregate identical selections before counting votes so a
        // multi-select answer contributes once to the question and once to each selected option.
        var counts = await db.Database.SqlQuery<ResponseCount>($"""
            WITH responses AS MATERIALIZED (
                SELECT e->>'id' AS question, e->'answer'->'selected' AS choices,
                    count(*) AS total, count(*) FILTER (WHERE (e->'score'->>'correct')::boolean) AS correct
                FROM attempts a JOIN participants p ON p.id = a.participant_id
                CROSS JOIN LATERAL jsonb_array_elements(a.state) e
                WHERE a.scope = {scope} AND p.variant = {variant} AND a.finished_at IS NOT NULL AND a.expires_at > {Now}
                    AND e->>'pollId' IS NULL AND e->>'answer' IS NOT NULL
                GROUP BY e->>'id', e->'answer'->'selected'
            )
            SELECT question::uuid, NULL::uuid AS choice, sum(total)::int AS total, sum(correct)::int AS correct
            FROM responses GROUP BY question
            UNION ALL
            SELECT question::uuid, choice::uuid, sum(total)::int, 0
            FROM responses CROSS JOIN LATERAL jsonb_array_elements_text(
                CASE WHEN jsonb_typeof(choices) = 'array' THEN choices ELSE '[]'::jsonb END) choice
            GROUP BY question, choice
            """).ToListAsync(token);
        var questions = counts.Where(c => c.Choice == null).ToDictionary(c => c.Question);
        // Never expose a key, accepted text, matching pairs or the original order through statistics.
        var labels = document?.Questions?.Select((q, i) => new
        {
            q.Id, number = i + 1, q.Type, text = q.Text ?? q.Image?.Alt,
            options = q.Type is "single" or "multiple" or "boolean" or "poll"
                ? q.Options?.Select(o => new { o.Id, text = o.Text ?? o.Image?.Alt }) : null
        });
        return new { labels, polls = await PollsAsync(run, token),
            questions = questions.Values.Select(q => new { q.Question, q.Total, q.Correct,
                percent = Math.Round(100m * q.Correct / q.Total, 2) }),
            choices = counts.Where(c => c.Choice != null).Select(c => new
            {
                c.Question, c.Choice, votes = c.Total, total = questions[c.Question].Total,
                percent = Math.Round(100m * c.Total / questions[c.Question].Total, 2)
            }) };
    }

    private async Task<object> LateResultAsync(Guid id, Player player, bool report, CancellationToken token)
    {
        if (report) throw EditorException.Missing();
        var p = await db.Participants.AsNoTracking()
            .SingleOrDefaultAsync(p => p.LateAttemptId == id && p.PlayerId == player.Id, token)
            ?? throw EditorException.Missing();
        await PrivilegedAsync(p.QuizId, player, token);
        return new
        {
            id, finishedAt = p.LateFinishedAt, p.Variant, available = false, details = (object?)null,
            thanks = p.Maximum == 0, points = p.Maximum > 0 ? p.LatePoints : null,
            maximum = p.Maximum > 0 ? p.Maximum : (long?)null,
            percent = p.Maximum > 0 ? Math.Round(100m * p.LatePoints!.Value / p.Maximum, 2) : (decimal?)null
        };
    }

    public async Task<object> ResultAsync(Guid id, Player player, bool report, CancellationToken token)
    {
        var a = await db.Attempts.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, token);
        if (a == null) return await LateResultAsync(id, player, report, token);
        var run = await db.PlayRuns.AsNoTracking().SingleAsync(r => r.Id == a.RunId, token);
        var manager = await PrivilegedAsync(run.QuizId, player, token);
        if (report ? !manager : a.PlayerId != player.Id) throw EditorException.Missing();
        if (a.FinishedAt == null && (a.NextCheck <= Now || a.EndBy(run) <= Now))
        {
            await attempts.SettleAsync(id, token);
            a = await db.Attempts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, token);
        }
        if (a == null || a.ExpiresAt <= Now) return await LateResultAsync(id, player, report, token);
        if (a.FinishedAt == null) throw EditorException.Conflict("Attempt is active.");
        var summary = await db.Participants.AsNoTracking().SingleAsync(p => p.Id == a.ParticipantId, token);
        var rules = a.Rules;
        var keys = report || rules.Reveal is "finish" or "question" ||
            rules.Reveal == "closed" && await ClosedAsync(run, token);
        var graded = summary.Maximum > 0;
        var counts = graded && (report || rules.ShowCounts);
        long? place = null;
        var cutoff = Now - CatalogRetry.Lifetime;
        if (graded && (report || rules.ShowPlace) && (!run.Catalog || !summary.Guest && a.FinishedAt > cutoff))
            place = run.Live ? (summary.LivePlace > 0 ? summary.LivePlace : null) :
                await Ranking(a.Scope, run.Catalog, cutoff).Where(r => r.Player == a.PlayerId)
                    .Select(r => (long?)r.Place).SingleOrDefaultAsync(token);
        var statistics = report || rules.ShowStatistics;
        var visible = access.Visible(true);
        var version = await db.QuizVersions.AsNoTracking().Where(v => v.Id == run.VersionId)
            .Select(v => new
            {
                v.Title, payload = keys || statistics ? v.Payload : null,
                current = !run.Catalog || visible.Any(c => c.Id == v.Id)
            }).SingleAsync(token);
        var canRetry = !report && !run.Live && version.current && (run.Catalog || run.ClosesAt > Now) &&
            (run.Rules.Limit == null || summary.Started < (long)run.Rules.Limit + summary.Extra);
        if (canRetry && !graded)
            canRetry = await PlayEntry.AvailablePolls(db, run, player, Now).AnyAsync(token);
        var doc = version.payload == null ? null : DocumentCodec.Decode(version.payload);
        object? details = null;
        if (keys && doc != null)
        {
            var questions = doc.Questions!.ToDictionary(q => q.Id);
            details = new AttemptSession(a, run, doc).Entries.Where(e => e.PollId == null || report && !questions[e.Id].Anonymous)
                .Select(e => new
                {
                    e.Id, questions[e.Id].Type, text = questions[e.Id].Text ?? questions[e.Id].Image?.Alt,
                    e.Answer, e.ElapsedMs, e.Score,
                    options = questions[e.Id].Options?.Select(o => new { o.Id, o.Text, o.Image }),
                    key = e.PollId == null ? AttemptSession.Key(questions[e.Id]) : null
                }).ToArray();
        }
        return new
        {
            a.Id, a.FinishedAt, summary.Variant, available = true, details, place,
            quizId = run.QuizId.Value, quizTitle = version.Title, run.Catalog, run.Live, a.RunId, a.ParticipantId,
            durationMs = (a.FinishedAt.Value - a.StartedAt).Ticks / TimeSpan.TicksPerMillisecond,
            summary.Completed, summary.BestAt, bestPoints = graded ? summary.Points : (long?)null,
            bestDurationMs = summary.DurationTicks / TimeSpan.TicksPerMillisecond,
            showBoard = graded && rules.ShowBoard && run.Rules.ShowBoard && (!run.Catalog || !summary.Guest),
            canRetry,
            name = report ? summary.PrivateName : null,
            thanks = !graded, points = graded ? a.Points : (long?)null, maximum = graded ? summary.Maximum : (long?)null,
            percent = graded ? Math.Round(100m * a.Points / summary.Maximum, 2) : (decimal?)null,
            correct = counts ? a.Correct : (int?)null, incorrect = counts ? summary.LiveWrong ?? (summary.Graded - a.Correct) : (int?)null,
            statistics = statistics ? await DistributionAsync(run, summary.Variant, doc, token) : null
        };
    }

    public async Task<object> StatisticsAsync(Guid id, int? variant, Guid? runId, Player player,
        ListOptions options, CancellationToken token)
    {
        var quiz = new QuizId(id);
        var copies = db.QuizWorkspaces.Where(w => w.SourceId == quiz).Select(w => w.QuizId);
        // Fetch both copy totals with the permission check, without multiplying runs by players.
        var totals = await ReportAccess(quiz, player).Where(allowed => allowed).Select(_ => new
        {
            copyRuns = db.PlayRuns.Count(r => !r.Catalog && copies.Contains(r.QuizId)),
            copyCompletions = db.Participants.Where(p => copies.Contains(p.QuizId)).Sum(p => (long)p.Completed)
        }).SingleOrDefaultAsync(token) ?? throw EditorException.Missing();
        var participants = db.Participants.AsNoTracking().Where(p => p.QuizId == quiz);
        if (variant != null) participants = participants.Where(p => p.Variant == variant);
        if (runId != null)
        {
            var selected = await db.PlayRuns.Where(r => r.QuizId == quiz && r.Id == runId)
                .Select(r => new { r.Catalog, Variant = db.QuizVersions.Where(v => v.Id == r.VersionId)
                    .Select(v => v.Variant).First() }).SingleOrDefaultAsync(token) ?? throw EditorException.Missing();
            participants = selected.Catalog
                ? participants.Where(p => p.Scope == id && p.Variant == selected.Variant)
                : participants.Where(p => p.Scope == runId);
        }
        // Include unfinished participants in the page total, but only completed results in the averages.
        var summaries = participants.GroupBy(p => p.Variant).Select(g => new
        {
            variant = g.Key, participants = g.Count(), completions = g.Sum(p => (long)p.Completed),
            points = g.Where(p => p.Completed > 0).Sum(p => (decimal)p.TotalPoints),
            maximum = g.Max(p => p.Completed > 0 ? p.Maximum : 0)
        });
        var versions = db.QuizVersions.Where(v => v.QuizId == quiz).GroupBy(v => v.Variant)
            .Select(g => new { variant = g.Key, publishedAt = g.Min(v => v.PublishedAt),
                count = g.Max(v => v.QuestionCount) });
        var variants = await (from s in summaries
                              join v in versions on s.variant equals v.variant
                              orderby s.variant
                              select new { s.variant, s.participants, s.completions, s.points, s.maximum,
                                  v.publishedAt, v.count }).ToListAsync(token);
        var page = await participants.OrderByDescending(p => p.LastCompletion).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.Scope, p.Variant, p.Name, p.PrivateName, p.Started, p.Extra, p.Completed,
                p.Points, p.Maximum, p.Correct, incorrect = p.LiveWrong ?? (p.Graded - p.Correct), p.DurationTicks, p.BestAt })
            .PageAsync(options, token, variants.Sum(v => v.participants));
        var ids = page.Items.Select(p => p.Id).ToArray();
        // One preview per participant. Full histories have independent pagination.
        var history = await db.Attempts.Where(a => ids.Contains(a.ParticipantId) &&
                a.FinishedAt != null && a.ExpiresAt > Now)
            .GroupBy(a => a.ParticipantId)
            .Select(g => g.OrderByDescending(a => a.FinishedAt).ThenBy(a => a.Id)
                .Select(a => new { a.Id, a.ParticipantId, a.RunId, a.FinishedAt, a.Points }).First())
            .ToListAsync(token);
        return new
        {
            variants = variants.Where(x => x.completions > 0).Select(x => new
            {
                x.variant, x.publishedAt, x.count, x.completions,
                average = x.maximum > 0 ? Math.Round(x.points * 100 / x.maximum / x.completions, 2) : (decimal?)null
            }),
            totals.copyRuns, totals.copyCompletions, participants = page, history
        };
    }

    public async Task<object> RunsAsync(Guid id, Player player, ListOptions options, CancellationToken token)
    {
        var quizId = new QuizId(id);
        if (!await PrivilegedAsync(quizId, player, token)) throw EditorException.Missing();
        return await db.PlayRuns.Where(r => r.QuizId == quizId).OrderByDescending(r => r.CreatedAt)
            .ThenBy(r => r.Id).Select(r => new
            {
                r.Id, r.Catalog, r.Live, r.VersionId, r.CreatedAt, r.ClosesAt, r.DetailsUntil, r.Rules,
                variant = db.QuizVersions.Where(v => v.Id == r.VersionId).Select(v => v.Variant).First(),
                active = r.Live
                    ? r.ClosesAt == null ? db.LiveSeats.Count(s => s.RunId == r.Id && !s.Removed && !s.Blocked) : 0
                    : db.Attempts.Count(a => a.RunId == r.Id && a.FinishedAt == null)
            }).PageAsync(options, token);
    }

    public async Task<object> DistributionForOwnerAsync(Guid id, Player player, CancellationToken token)
    {
        var run = await db.PlayRuns.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, token)
            ?? throw EditorException.Missing();
        if (run.Live && run.ClosesAt == null || !await PrivilegedAsync(run.QuizId, player, token)) throw EditorException.Missing();
        var version = await db.QuizVersions.AsNoTracking().Where(v => v.Id == run.VersionId)
            .Select(v => new { v.Variant, v.Payload }).SingleAsync(token);
        return await DistributionAsync(run, version.Variant,
            version.Payload == null ? null : DocumentCodec.Decode(version.Payload), token);
    }

    public async Task<object> HistoryAsync(Guid id, Player player, ListOptions options, CancellationToken token)
    {
        var now = Now;
        var participant = await db.Participants.Where(p => p.Id == id)
            .Select(p => new { p.QuizId, p.PlayerId, p.Variant, p.Maximum }).SingleOrDefaultAsync(token)
            ?? throw EditorException.Missing();
        if (!await PrivilegedAsync(participant.QuizId, player, token) && participant.PlayerId != player.Id)
            throw EditorException.Missing();
        // Never load answer JSON, keys or poll selections for the list.
        return await db.Attempts.Where(a => a.ParticipantId == id && a.FinishedAt != null && a.ExpiresAt > now)
            .OrderByDescending(a => a.FinishedAt).ThenBy(a => a.Id)
            .Select(a => new
            {
                a.Id, a.ParticipantId, a.RunId, participant.Variant, a.StartedAt, a.FinishedAt, a.ExpiresAt,
                points = participant.Maximum > 0 ? (long?)a.Points : null,
                maximum = participant.Maximum > 0 ? (long?)participant.Maximum : null
            }).PageAsync(options, token);
    }

    public async Task<object> MineAsync(Player player, ListOptions options, CancellationToken token)
        => await db.Participants.Where(p => p.PlayerId == player.Id && p.Completed > 0 &&
                db.Quizzes.Any(q => q.Id == p.QuizId && !(q.DeletedAt <= Now.AddDays(-1))))
            .OrderByDescending(p => p.LastCompletion).ThenBy(p => p.Id).Select(p => new
            {
                participantId = p.Id, quizId = p.QuizId.Value, p.Scope, p.Variant, p.Completed, p.BestAt,
                quizTitle = (from w in db.QuizWorkspaces
                             join v in db.QuizVersions on w.PublishedId equals v.Id
                             where w.QuizId == p.QuizId
                             select v.Title).FirstOrDefault(),
                p.Points, p.Maximum, p.DurationTicks,
                latest = db.Attempts.Where(a => a.ParticipantId == p.Id && a.FinishedAt != null && a.ExpiresAt > Now)
                    .OrderByDescending(a => a.FinishedAt).ThenBy(a => a.Id).Select(a => (Guid?)a.Id).FirstOrDefault()
            }).PageAsync(options, token);
}
