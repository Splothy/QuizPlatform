using System.Text.Json.Serialization;
using Domain.Quizzes.Editor;

namespace Domain.Quizzes.Play;

// Null inherits the publication. A zero explicitly disables the corresponding timer.
public sealed record RunOverrides(int? Seconds = null, int? TotalSeconds = null,
    bool? ShuffleQuestions = null, bool? ShuffleAnswers = null);

public sealed record PlayRules(int? Limit = 1, bool Free = false, bool Game = false,
    string Reveal = "finish", bool ShowCounts = true, bool ShowPlace = true, bool ShowBoard = true,
    bool ShowStatistics = false, bool AllowGuests = true, bool AllowFinish = false, int GraceMinutes = 60,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RunOverrides? Overrides = null)
{
    public QuizDocument Apply(QuizDocument doc)
    {
        if (Overrides is not { } settings) return doc;
        var defaults = doc.Defaults!;
        return doc with
        {
            Defaults = defaults with
            {
                Seconds = settings.Seconds ?? defaults.Seconds,
                TotalSeconds = settings.TotalSeconds ?? defaults.TotalSeconds,
                ShuffleQuestions = settings.ShuffleQuestions ?? defaults.ShuffleQuestions,
                ShuffleAnswers = settings.ShuffleAnswers ?? defaults.ShuffleAnswers
            },
            Questions = settings.Seconds == null ? doc.Questions :
                doc.Questions!.Select(q => q.Seconds.HasValue ? q with { Seconds = null } : q).ToArray()
        };
    }
}

public sealed class PlayRun
{
    // Catalogue publications share a scope across variants. Invitations have a private scope.
    public Guid Id { get; init; } = Guid.NewGuid();
    public required QuizId QuizId { get; init; }
    public Guid VersionId { get; init; }
    public bool Live { get; init; }
    // Compact room summary survives expiry of seats and answers. Null for ordinary runs.
    public DateTime? LiveStartedAt { get; set; }
    public int? Audience { get; set; }
    public int? PeakPlayers { get; set; }
    public int? Reconnects { get; set; }
    public int? HostLosses { get; set; }
    public bool? Cancelled { get; set; }
    public bool Catalog { get; init; }
    public Guid Scope => Catalog ? QuizId.Value : Id;
    public required PlayRules Rules { get; set; }
    public int RetentionDays { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? ClosesAt { get; set; }
    public DateTime? DetailsUntil { get; set; }
    public string? Code { get; set; }
    public Guid? Key { get; set; }
    public Guid[] Polls { get; init; } = [];
}

public sealed class ReservedCode
{
    public required string Code { get; init; }
    public DateTime ReleaseAt { get; set; }
}

public sealed class Poll
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required QuizId QuizId { get; init; }
    public Guid QuestionId { get; init; }
    public bool Anonymous { get; init; }
    public required Guid[] Options { get; init; }
    public required int[] Counts { get; set; }
    public DateTime? ClosesAt { get; set; }
}

public sealed class Participation
{
    public Guid PollId { get; init; }
    public Guid PlayerId { get; init; }
}
