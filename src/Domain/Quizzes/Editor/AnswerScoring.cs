using System.Numerics;

namespace Domain.Quizzes.Editor;

public sealed record ResponseInput(Guid[]? Selected = null, string? Text = null,
    Dictionary<Guid, string>? Matches = null);
public sealed record AnswerScore(bool? Correct, int Points, int Maximum);

public static class AnswerScoring
{
    public static AnswerScore Evaluate(Prompt question, QuizDefaults rules, ResponseInput answer,
        long elapsedMs, bool game)
    {
        var options = question.Options ?? [];
        var selected = answer.Selected ?? [];
        var valid = options.Select(o => o.Id).ToHashSet();
        if (elapsedMs < 0 || selected.Distinct().Count() != selected.Length ||
            selected.Any(id => !valid.Contains(id)) || answer.Matches?.Keys.Any(id => !valid.Contains(id)) == true)
            throw new ArgumentException("Invalid answer or time.");
        if (question.Type == "poll")
        {
            if (question.SingleChoice && selected.Length != 1)
                throw new ArgumentException("Choose one poll option.");
            return new(null, 0, 0);
        }
        var max = question.MaxPoints(rules);
        var limit = question.Time(rules) * 1000L;
        if (limit > 0 && elapsedMs > limit) return new(false, 0, max);

        var partial = question.Partial ?? rules.Partial;
        // Keep the fraction exact through penalties and speed. For example, 3 × 5/6 must round up.
        BigInteger earned;
        BigInteger possible;
        bool correct;
        switch (question.Type)
        {
            case "text":
                var comparison = question.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                correct = question.Accepted!.Any(a => string.Equals(Clean(a), Clean(answer.Text), comparison));
                earned = correct ? 1 : 0;
                possible = 1;
                break;
            case "order":
                var positions = selected.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
                var pairs = 0;
                for (var i = 0; i < options.Length; i++)
                for (var j = i + 1; j < options.Length; j++)
                    if (positions.TryGetValue(options[i].Id, out var a) &&
                        positions.TryGetValue(options[j].Id, out var b) && a < b) pairs++;
                earned = pairs;
                possible = options.Length * (options.Length - 1) / 2;
                correct = earned == possible;
                break;
            case "matching":
                var matches = answer.Matches ?? [];
                if (matches.Values.Distinct().Count() != matches.Count ||
                    matches.Values.Any(v => !options.Any(o => o.Match == v)))
                    throw new ArgumentException("Invalid matching options.");
                earned = options.Count(o => matches.GetValueOrDefault(o.Id) == o.Match);
                possible = options.Length;
                correct = earned == possible;
                break;
            default:
                if (question.Type != "multiple" && selected.Length > 1) throw new ArgumentException("Choose one answer.");
                var keys = options.Where(o => o.Correct).Select(o => o.Id).ToHashSet();
                var hits = selected.Count(keys.Contains);
                var errors = selected.Length - hits;
                correct = hits == keys.Count && errors == 0;
                earned = hits;
                possible = keys.Count;
                if (errors == 0) break;
                switch (question.Penalty ?? rules.Penalty)
                {
                    case "zero":
                        earned = 0;
                        break;
                    case "proportional":
                        var wrong = options.Length - keys.Count;
                        earned = earned * wrong - errors * possible;
                        possible *= wrong;
                        break;
                    case "custom":
                        var percent = question.Percent ?? rules.Percent;
                        var scale = BigInteger.Pow(10, percent.Scale);
                        var units = new BigInteger(percent * (decimal)scale);
                        earned = earned * 100 * scale - errors * units * possible;
                        possible *= 100 * scale;
                        break;
                }
                break;
        }
        if (earned <= 0 || !partial && !correct) return new(correct, 0, max);
        earned *= max;
        if (game && limit > 0)
        {
            earned *= 2 * limit - elapsedMs;
            possible *= 2 * limit;
        }
        return new(correct, (int)((earned + possible / 2) / possible), max);
    }

    private static string Clean(string? value)
        => string.Join(" ", (value ?? "").Normalize().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
