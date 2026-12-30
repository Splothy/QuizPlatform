using Application.Quizzes.Play;
using Domain.Quizzes.Editor;
using FluentValidation;

namespace Application.Quizzes.Editor;

public static class Preview
{
    public static object Build(DraftResult draft, Guid? questionId)
    {
        var doc = draft.Document;
        var rules = doc.Defaults!;
        var questions = doc.Questions!.Select((prompt, i) => new { prompt, number = i + 1 })
            .Where(x => questionId == null || x.prompt.Id == questionId).ToArray();
        if (questionId.HasValue && questions.Length == 0) throw EditorException.Missing();
        var ready = questions.Where(x => !PublicationRules.Validate(x.prompt, rules).Any()).ToArray();
        var skipped = questions.Except(ready).Select(x => x.number).ToArray();
        if (rules.ShuffleQuestions) Random.Shared.Shuffle(ready);
        return new
        {
            draft.Revision, total = questions.Length, ready = ready.Length, skipped,
            maxPoints = ready.Sum(x => (long)x.prompt.MaxPoints(rules)),
            rules.TotalSeconds, errors = PublicationRules.Errors(doc),
            questions = ready.Select((x, i) => new
            {
                position = i + 1, x.number, x.prompt.Id, x.prompt.Type, x.prompt.Text, x.prompt.Image,
                x.prompt.Anonymous, x.prompt.SingleChoice,
                seconds = x.prompt.Time(rules), points = x.prompt.MaxPoints(rules),
                options = Choices(x.prompt, rules.ShuffleAnswers),
                matches = x.prompt.Type == "matching"
                    ? Matches(x.prompt) : null
            })
        };
    }

    private static object[] Choices(Prompt prompt, bool shuffle)
    {
        var choices = (prompt.Options ?? []).Select(o => (object)new { o.Id, o.Text, o.Image }).ToArray();
        if (prompt.Type == "order" || shuffle && prompt.Type != "boolean") Random.Shared.Shuffle(choices);
        return choices;
    }

    private static string[] Matches(Prompt prompt)
    {
        var matches = prompt.Options!.Select(o => o.Match!).ToArray();
        Random.Shared.Shuffle(matches);
        return matches;
    }

    public static AnswerScore Score(DraftResult draft, long revision, Guid id, ResponseInput answer, long ms, bool game)
    {
        if (draft.Revision != revision) throw EditorException.Conflict("Draft changed. Refresh the preview.");
        var prompt = draft.Document.Questions!.SingleOrDefault(p => p.Id == id) ?? throw EditorException.Missing();
        var rules = draft.Document.Defaults!;
        if (PublicationRules.Validate(prompt, rules).Any()) throw EditorException.Invalid("Incomplete question.");
        new ResponseInputValidator().ValidateAndThrow(answer);
        try { return AnswerScoring.Evaluate(prompt, rules, answer, ms, game); }
        catch (ArgumentException e) { throw EditorException.Invalid(e.Message); }
    }
}
