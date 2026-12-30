namespace Domain.Quizzes.Editor;

public sealed record ImageUse(Guid AssetId, string? Alt = null);
public sealed record Choice(Guid Id, string? Text = null, ImageUse? Image = null, bool Correct = false,
    string? Match = null);

public sealed record QuizDefaults(int Points = 1000, int Seconds = 0, bool Partial = false,
    string Penalty = "none", decimal Percent = 0, int TotalSeconds = 0,
    bool ShuffleQuestions = false, bool ShuffleAnswers = false, bool ShowAnswers = true);

public sealed record Prompt(Guid Id, string Type, string? Text = null, Choice[]? Options = null,
    ImageUse? Image = null, string[]? Accepted = null, bool CaseSensitive = false,
    int? Points = null, int? Seconds = null, bool? Partial = null, string? Penalty = null,
    decimal? Percent = null, bool Anonymous = false, bool SingleChoice = false)
{
    public int MaxPoints(QuizDefaults rules) => Type == "poll" ? 0 : Points ?? rules.Points;
    public int Time(QuizDefaults rules) => Seconds ?? rules.Seconds;
}

public sealed record QuizDocument(string? Title = null, string? Description = null, Guid[]? CategoryIds = null,
    ImageUse? Cover = null, QuizDefaults? Defaults = null, Prompt[]? Questions = null)
{
    public QuizDocument Normalize() => this with
    {
        Title = Title?.Trim() ?? "", Description = Description?.Trim() ?? "",
        CategoryIds = CategoryIds ?? [], Questions = Questions ?? [], Defaults = Defaults ?? new()
    };

    public QuizDocument MapImages(Func<ImageUse, ImageUse> map)
    {
        ImageUse? Convert(ImageUse? image) => image == null ? null : map(image);
        return this with
        {
            Cover = Convert(Cover),
            Questions = Questions!.Select(q => q with
            {
                Image = Convert(q.Image),
                Options = q.Options?.Select(o => o with { Image = Convert(o.Image) }).ToArray()
            }).ToArray()
        };
    }

    public Guid[] Assets() => Questions!.SelectMany(q => (q.Options ?? []).Select(o => o.Image).Append(q.Image))
        .Append(Cover).OfType<ImageUse>().Select(i => i.AssetId).Distinct().ToArray();

    public long? Duration()
    {
        if (Defaults!.TotalSeconds > 0) return Defaults.TotalSeconds;
        return Questions!.Any(q => q.Time(Defaults) == 0) ? null : Questions!.Sum(q => (long)q.Time(Defaults));
    }
}
