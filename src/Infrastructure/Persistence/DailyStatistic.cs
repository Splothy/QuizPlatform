using Domain.Quizzes;

namespace Infrastructure.Persistence;

// One row per quiz and UTC start date. No answers, choices, names or player IDs.
public sealed class DailyStatistic
{
    public required QuizId QuizId { get; init; }
    public DateOnly Day { get; init; }
    public long Completed { get; set; }
    public long Live { get; set; }
    public long Repeats { get; set; }
    public long Graded { get; set; }
    public double ScoreSum { get; set; }
    public double Seconds { get; set; }
}
