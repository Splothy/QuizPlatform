namespace Domain.Quizzes.Editor;

public static class PublicationRules
{
    public static string? CheckShape(QuizDocument document)
    {
        var ids = document.CategoryIds!;
        if (ids.Length > 3 || ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Length)
            return "Choose up to three distinct categories.";
        var seen = new HashSet<Guid>();
        foreach (var q in document.Questions!)
        {
            if (q == null || q.Id == Guid.Empty || !seen.Add(q.Id))
                return "Each question needs a unique nonempty ID.";
            if (q.Options is { Length: > 6 } || q.Accepted is { Length: > 6 })
                return "Use at most six options or accepted answers.";
            if (q.Options is not { } options) continue;
            var optionIds = new HashSet<Guid>();
            if (options.Any(o => o == null || o.Id == Guid.Empty || !optionIds.Add(o.Id)))
                return "Each answer needs a unique nonempty ID within its question.";
        }
        return null;
    }

    public static Dictionary<string, string[]> LengthErrors(QuizDocument document)
    {
        var errors = new Dictionary<string, string[]>();
        void Check(string path, string? value, int maximum)
        {
            if (value?.Length > maximum) errors[path] = [$"Максимальна довжина — {maximum} символів."];
        }

        Check("title", document.Title, QuizLimits.Title);
        Check("description", document.Description, QuizLimits.Description);
        Check("cover.alt", document.Cover?.Alt, QuizLimits.ImageAlt);
        for (var i = 0; i < document.Questions!.Length; i++)
        {
            var q = document.Questions[i];
            var path = $"questions[{i}]";
            Check($"{path}.text", q.Text, QuizLimits.Question);
            Check($"{path}.image.alt", q.Image?.Alt, QuizLimits.ImageAlt);
            if (q.Accepted != null)
                for (var j = 0; j < q.Accepted.Length; j++)
                    Check($"{path}.accepted[{j}]", q.Accepted[j], QuizLimits.TextAnswer);
            if (q.Options == null) continue;
            for (var j = 0; j < q.Options.Length; j++)
            {
                var option = q.Options[j];
                var key = $"{path}.options[{j}]";
                Check($"{key}.text", option.Text, QuizLimits.Choice);
                Check($"{key}.match", option.Match, QuizLimits.Choice);
                Check($"{key}.image.alt", option.Image?.Alt, QuizLimits.ImageAlt);
            }
        }
        return errors;
    }

    public static Dictionary<string, string[]> Errors(QuizDocument document)
    {
        var errors = LengthErrors(document);
        if (string.IsNullOrWhiteSpace(document.Title)) errors["title"] = ["Вкажіть назву."];
        if (string.IsNullOrWhiteSpace(document.Description)) errors["description"] = ["Вкажіть опис."];
        if (document.CategoryIds!.Length is < 1 or > 3) errors["categoryIds"] = ["Виберіть від 1 до 3 категорій."];
        if (document.Questions!.Length == 0) errors["questions"] = ["Додайте принаймні одне запитання."];
        var rules = document.Defaults!;
        if (rules.Points is < 1 or > 1_000_000 || rules.Seconds < 0 || rules.TotalSeconds < 0 ||
            !ValidPenalty(rules.Penalty, rules.Percent)) errors["defaults"] = ["Перевірте таймер, бали й штрафи."];
        for (var i = 0; i < document.Questions.Length; i++)
        {
            var issues = Validate(document.Questions[i], rules).ToArray();
            if (issues.Length != 0) errors[$"questions[{i}]"] = issues;
        }
        return errors;
    }

    private static bool ValidPenalty(string? rule, decimal percent)
        => rule is "none" or "proportional" or "zero" || rule == "custom" && percent is >= 0 and <= 100;

    public static IEnumerable<string> Validate(Prompt q, QuizDefaults rules)
    {
        if (string.IsNullOrWhiteSpace(q.Text) && q.Image == null)
            yield return "Вкажіть текст або зображення запитання.";
        if (q.Time(rules) < 0 || (q.Type != "poll" && q.MaxPoints(rules) is < 1 or > 1_000_000) ||
            !ValidPenalty(q.Penalty ?? rules.Penalty, q.Percent ?? rules.Percent))
            yield return "Перевірте бали, таймер і штраф.";
        if (q.Anonymous && q.Type != "poll") yield return "Анонімність доступна лише для опитування.";
        if (q.SingleChoice && q.Type != "poll") yield return "Режим вибору доступний лише для опитування.";
        var options = q.Options ?? [];
        if (q.Type == "text")
        {
            if (q.Accepted is not { Length: >= 1 and <= 6 } || q.Accepted.Any(string.IsNullOrWhiteSpace) ||
                options.Length > 0) yield return "Вкажіть від 1 до 6 допустимих відповідей.";
            yield break;
        }
        if (q.Accepted is { Length: > 0 }) yield return "Текстові ключі тут недоступні.";
        if (options.Length is < 2 or > 6) yield return "Потрібно від 2 до 6 варіантів або пар.";
        if (options.Any(o => string.IsNullOrWhiteSpace(o.Text) && string.IsNullOrWhiteSpace(o.Image?.Alt)))
            yield return "Додайте текст або зображення з альтернативним описом до кожного варіанта.";
        var correct = options.Count(o => o.Correct);
        switch (q.Type)
        {
            case "boolean":
                if (!options.Select(o => o.Text).SequenceEqual(["Правда", "Неправда"]))
                    yield return "Варіанти мають бути «Правда» та «Неправда».";
                goto case "single";
            case "single":
                if (correct != 1) yield return "Позначте одну правильну відповідь.";
                break;
            case "multiple":
                if (correct == options.Length && (q.Penalty ?? rules.Penalty) == "proportional")
                    yield return "Для пропорційного штрафу потрібен неправильний варіант.";
                if (correct == 0) yield return "Позначте правильні відповіді.";
                break;
            case "matching":
                if (options.Any(o => string.IsNullOrWhiteSpace(o.Match)) ||
                    options.Select(o => o.Match?.Trim()).Distinct().Count() != options.Length)
                    yield return "Заповніть різні праві частини пар.";
                goto case "order";
            case "order":
            case "poll":
                if (correct > 0) yield return "Для цього типу не позначають правильні варіанти.";
                break;
            default:
                yield return "Виберіть тип запитання.";
                break;
        }
    }
}
