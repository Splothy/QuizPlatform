using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Application.Quizzes.Editor;
using Domain.Quizzes;
using Domain.Quizzes.Editor;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Editor;

internal static class DocumentCodec
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    // Old documents remain readable and comparable even if they exceed today's limits.
    public static string EncodeForWrite(QuizDocument doc, Dictionary<string, string[]>? errors = null)
    {
        errors ??= PublicationRules.LengthErrors(doc);
        if (errors.Count != 0) throw new EditorException(400, "Invalid quiz.", errors);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(doc, Json);
        if (bytes.Length > QuizLimits.DocumentBytes)
            throw new EditorException(400, "Quiz too large.", new()
            {
                ["document"] = [$"Розмір квізу перевищує {QuizLimits.DocumentBytes / 1024} КіБ."]
            });
        return Encoding.UTF8.GetString(bytes);
    }

    public static string Encode(QuizDocument doc) => JsonSerializer.Serialize(doc, Json);
    public static QuizDocument Decode(string payload) => JsonSerializer.Deserialize<QuizDocument>(payload, Json)!;
    public static QuizDocument Published(QuizVersion version)
        => Decode(version.Payload!) with { CategoryIds = version.CategoryIds };

    public static bool SameVariant(QuizDocument a, QuizDocument b)
    {
        if (a.Defaults!.TotalSeconds != b.Defaults!.TotalSeconds ||
            a.Questions!.Length != b.Questions!.Length) return false;
        for (var i = 0; i < a.Questions.Length; i++)
        {
            var left = a.Questions[i];
            var right = b.Questions[i];
            if (EffectiveQuestion(left, a.Defaults) != EffectiveQuestion(right, b.Defaults) ||
                !(left.Options ?? []).SequenceEqual(right.Options ?? []) ||
                !(left.Accepted ?? []).SequenceEqual(right.Accepted ?? [])) return false;
        }
        return true;
    }

    // Compare effective question rules, regardless of whether they were inherited or set explicitly.
    private static Prompt EffectiveQuestion(Prompt q, QuizDefaults defaults)
    {
        var partial = q.Type is "multiple" or "order" or "matching" && (q.Partial ?? defaults.Partial);
        var penalty = partial && q.Type == "multiple" ? q.Penalty ?? defaults.Penalty : "none";
        return q with
        {
            Options = null, Accepted = null, Seconds = q.Time(defaults), Points = q.MaxPoints(defaults),
            Partial = partial, Penalty = penalty, Percent = penalty == "custom" ? q.Percent ?? defaults.Percent : 0
        };
    }

    public static async Task<QuizDocument> CurrentAsync(ApplicationDbContext db, Quiz quiz, QuizWorkspace? work,
        CancellationToken token)
    {
        if (work != null)
        {
            var payload = work.Draft ?? await db.QuizVersions.Where(v => v.Id == work.PublishedId)
                .Select(v => v.Payload).SingleAsync(token);
            return Decode(payload!) with { CategoryIds = Categories(quiz) };
        }

        // Existing quizzes remain readable with their original question and answer IDs.
        var original = await db.Questions.AsNoTracking().Where(q => q.QuizId == quiz.Id)
            .Include(q => q.Answers).OrderBy(q => q.Position).ToListAsync(token);
        return FromLegacy(quiz, original);
    }

    private static Guid[] Categories(Quiz quiz)
        => quiz.QuizCategories.Select(c => c.CategoryId.Value).Order().ToArray();

    internal static QuizDocument FromLegacy(Quiz quiz, IEnumerable<Question> original)
    {
        var questions = original.Select(q => new Prompt(q.Id.Value, "single", q.Text,
            q.Answers.OrderBy(a => a.Position).Select(a =>
                new Choice(a.Id.Value, a.Text, Correct: a.IsCorrect)).ToArray())).ToArray();
        var defaults = new QuizDefaults(Seconds: quiz.Settings.TimeLimitSeconds ?? 0,
            ShuffleQuestions: quiz.Settings.ShuffleQuestions == true, ShowAnswers: quiz.Settings.ShowCorrectAnswers != false);
        return new QuizDocument(quiz.Title, quiz.Description, Categories(quiz), Defaults: defaults, Questions: questions);
    }
}
