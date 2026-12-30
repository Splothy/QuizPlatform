using System.Text.Json;
using Application.Quizzes.Editor;
using Application.Quizzes.Play;
using Domain.Quizzes.Editor;
using Domain.Quizzes.Play;

namespace Infrastructure.Play;

// A short-lived view over the saved attempt. The client never receives the document or answer keys.
internal sealed class AttemptSession(Attempt attempt, PlayRun run, QuizDocument doc)
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        { IgnoreReadOnlyProperties = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
    private readonly Dictionary<Guid, Prompt> questions = doc.Questions!.ToDictionary(q => q.Id);
    public Entry[] Entries { get; } = JsonSerializer.Deserialize<Entry[]>(attempt.State, Json)!;
    public Entry Current => Entries[attempt.Position];
    public bool Last => attempt.Position == Entries.Length - 1;
    public Prompt Question => questions[Current.Id];

    public static string Initialize(QuizDocument doc, Dictionary<Guid, Guid> polls)
    {
        var entries = doc.Questions!.Where(q => q.Type != "poll" || polls.ContainsKey(q.Id)).Select(q =>
        {
            var choices = (q.Options ?? []).Select(o => o.Id).ToArray();
            var matches = q.Type == "matching" ? Enumerable.Range(0, choices.Length).ToArray() : [];
            if (q.Type == "order" || doc.Defaults!.ShuffleAnswers && q.Type != "boolean")
                Random.Shared.Shuffle(choices);
            Random.Shared.Shuffle(matches);
            return new Entry { Id = q.Id, Options = choices, Matches = matches,
                PollId = q.Type == "poll" ? polls[q.Id] : null };
        }).ToArray();
        if (entries.Length == 0) throw EditorException.Conflict("Voting is closed or already completed.");
        if (doc.Defaults!.ShuffleQuestions) Random.Shared.Shuffle(entries);
        return JsonSerializer.Serialize(entries, Json);
    }

    private DateTime? QuestionDeadline => !attempt.Rules.Free && Question.Time(doc.Defaults!) > 0
        ? attempt.QuestionStart.AddSeconds(Question.Time(doc.Defaults!)) : null;

    public void Save()
    {
        attempt.State = JsonSerializer.Serialize(Entries, Json);
        Schedule();
    }

    public void Schedule()
    {
        if (attempt.FinishedAt != null) attempt.NextCheck = null;
        else
        {
            var end = attempt.EndBy(run);
            attempt.NextCheck = QuestionDeadline < end ? QuestionDeadline : end;
        }
    }

    public static object Key(Prompt q) => q.Type switch
    {
        "text" => new { q.Accepted, q.CaseSensitive },
        "order" => new { order = q.Options!.Select(o => o.Id) },
        "matching" => new { pairs = q.Options!.Select(o => new { o.Id, o.Match }) },
        _ => new { correct = q.Options!.Where(o => o.Correct).Select(o => o.Id) }
    };

    public object View(DateTime now, Guid? feedback = null)
    {
        var active = attempt.FinishedAt == null;
        var q = Question;
        var entry = Current;
        var choices = (q.Options ?? []).ToDictionary(o => o.Id);
        return new
        {
            attemptId = attempt.Id, attempt.Epoch, serverNow = now, attempt.StartedAt, attempt.FinishedAt,
            deadlineUtc = active ? attempt.TestDeadline(run) : null,
            disconnectAt = active ? attempt.LastSeen.AddMinutes(15) : (DateTime?)null,
            attempt.Deadline, questionDeadlineUtc = active ? QuestionDeadline : null,
            attempt.Rules.Free, total = Entries.Length, position = attempt.Position + 1,
            progress = active && attempt.Rules.Free
                ? Entries.Select(e => new { questionId = e.Id, e.Answered }) : null,
            question = !active ? null : new
            {
                q.Id, q.Type, q.Text, q.Image, q.Anonymous, q.SingleChoice, entry.Revision, entry.Answered, entry.Confirmed,
                entry.Answer, entry.RequestId,
                options = entry.Options.Select(id => new { id, choices[id].Text, choices[id].Image }),
                matches = entry.Matches.Select(i => q.Options![i].Match),
                points = q.MaxPoints(doc.Defaults!)
            },
            feedback = feedback is Guid id && !attempt.Rules.Free && attempt.Rules.Reveal == "question"
                && questions[id].Type != "poll" && Entries.Single(e => e.Id == id).Confirmed
                ? new { questionId = id, key = Key(questions[id]) } : null
        };
    }

    public void Navigate(Guid id, DateTime now)
    {
        if (!attempt.Rules.Free) throw EditorException.Conflict("Sequential test.");
        var index = Array.FindIndex(Entries, e => e.Id == id);
        if (index < 0) throw EditorException.Missing();
        TrackTime(now);
        attempt.Position = index;
    }

    private void TrackTime(DateTime now)
    {
        Current.ElapsedMs += Math.Max(0, (now - attempt.QuestionStart).Ticks / TimeSpan.TicksPerMillisecond);
        attempt.QuestionStart = now;
    }

    internal static bool ClearDraft(AnswerInput input) =>
        !input.Confirm && input.Answer is { Selected: null, Matches: null, Text: null };

    public void Validate(AnswerInput input) =>
        Validate(input, Question, Current, doc.Defaults!, Question.Type != "poll" && ClearDraft(input));

    internal static void Validate(AnswerInput input, Prompt q, Entry current, QuizDefaults defaults, bool clear = false)
    {
        var answer = input.Answer;
        var selected = answer.Selected ?? [];
        if (input.RequestId == Guid.Empty || input.Revision != current.Revision || current.Confirmed ||
            input.QuestionId != current.Id || input.Revision < 0)
            throw EditorException.Conflict("Answer already accepted or changed. Reload progress.");
        if (clear) return;
        var valid = q.Type switch
        {
            "text" => !string.IsNullOrWhiteSpace(answer.Text) && answer.Text.Length <= QuizLimits.TextAnswer,
            "matching" => answer.Matches is { Count: > 0 },
            "multiple" or "order" or "poll" => selected.Length > 0,
            _ => selected.Length == 1
        };
        if (!valid || (q.Type != "text" && answer.Text != null) ||
            (q.Type != "matching" && answer.Matches != null) ||
            ((q.Type is "matching" or "text") && selected.Length != 0))
            throw EditorException.Invalid("Answer does not match this question.");
        try { AnswerScoring.Evaluate(q, defaults, answer, 0, false); }
        catch (ArgumentException ex) { throw EditorException.Invalid(ex.Message); }
    }

    public void Store(AnswerInput input, DateTime now)
    {
        var e = Current;
        e.RequestId = input.RequestId;
        e.Revision++;
        e.Answer = Question.Anonymous || ClearDraft(input) ? null : input.Answer;
        if (attempt.Rules.Free) TrackTime(now);
        else e.ElapsedMs = Math.Max(0, (now - attempt.QuestionStart).Ticks / TimeSpan.TicksPerMillisecond);
        e.Confirmed = Question.Type == "poll" || !attempt.Rules.Free && input.Confirm;
    }

    public void Advance(DateTime at)
    {
        if (!Current.Confirmed)
        {
            Current.ElapsedMs = (at - attempt.QuestionStart).Ticks / TimeSpan.TicksPerMillisecond;
            Current.Confirmed = Current.PollId == null;
        }
        attempt.Position++;
        attempt.QuestionStart = at;
    }

    // Return the effective end instant, even when the process woke up after the deadline.
    public DateTime? Expire(DateTime now)
    {
        var end = attempt.EndBy(run);
        while (QuestionDeadline is { } due && due <= now && due <= end)
        {
            if (Last) return due;
            Advance(due);
        }
        return now >= end ? end : null;
    }

    public void Grade(DateTime at)
    {
        if (attempt.Rules.Free) TrackTime(at);
        foreach (var entry in Entries)
        {
            var q = questions[entry.Id];
            if (q.Type == "poll") continue;
            if (!entry.Confirmed && !attempt.Rules.Free && entry == Current)
                entry.ElapsedMs = (at - attempt.QuestionStart).Ticks / TimeSpan.TicksPerMillisecond;
            var prompt = attempt.Rules.Free ? q with { Seconds = 0 } : q;
            var elapsed = !entry.Confirmed && attempt.Rules.Game
                ? prompt.Time(doc.Defaults!) * 1000L : entry.ElapsedMs;
            var score = entry.Answer == null ? new AnswerScore(false, 0, q.MaxPoints(doc.Defaults!))
                : AnswerScoring.Evaluate(prompt, doc.Defaults!, entry.Answer, elapsed, attempt.Rules.Game);
            entry.Score = score;
            if (score.Correct == true) attempt.Correct++;
            attempt.Points += score.Points;
        }
    }

    public bool ContainsMedia(Guid id)
        => Question.Image?.AssetId == id || Question.Options?.Any(o => o.Image?.AssetId == id) == true;
}
