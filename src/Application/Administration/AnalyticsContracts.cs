namespace Application.Administration;

public sealed record AnalyticsFilter(string? Period = null, DateOnly? From = null, DateOnly? To = null)
{
    public (DateOnly From, DateOnly To) Resolve(DateOnly today)
    {
        if (From != null || To != null || Period == "custom")
        {
            if (Period is not (null or "custom") || From is not { } start || To is not { } end ||
                end > today || start > end || end.DayNumber - start.DayNumber >= 366 || start.DayNumber < 366)
                throw AdminException.Invalid("Choose an inclusive UTC range of 1 to 366 days ending no later than today.");
            return (start, end);
        }
        return Period switch
        {
            "today" => (today, today),
            null or "7d" => (today.AddDays(-6), today),
            "30d" => (today.AddDays(-29), today),
            _ => throw AdminException.Invalid("Period must be today, 7d, 30d or custom.")
        };
    }
}

public sealed record AnalyticsMetrics(long Registrations, long Blocks, long Deletions,
    long ActiveUsers, long Guests, double? GuestPercent, long CreatedQuizzes, long PublishedQuizzes,
    long Copies, long Started, long Completed, long RepeatAttempts, long SoloAttempts, long LiveAttempts,
    double? CompletionPercent, double? AverageSeconds, double? AverageScorePercent,
    long InvitationRuns, long LiveGames, long CancelledGames, double? AverageAudience,
    int PeakAudience, int PeakConnected, double? AverageGameSeconds, long Reconnects, long HostLosses);

public sealed record AnalyticsPeriod(DateOnly From, DateOnly To, AnalyticsMetrics Metrics);
public sealed record AnalyticsDay(DateOnly Day, AnalyticsMetrics Metrics);
public sealed record PopularItem(Guid Id, string Name, long Players);
public sealed record AnalyticsHour(int Hour, long Games);
public sealed record AnalyticsInventory(long Users, long Blocked, long Deleted, long DailyActive,
    long WeeklyActive, long MonthlyActive, Dictionary<string, long> Profiles,
    Dictionary<string, long> RegistrationMethods, long Quizzes, long Published, long Private,
    long Drafts, long Copies, double? AverageQuestions, Dictionary<string, long> QuestionTypes);
public sealed record AnalyticsReport(DateTime GeneratedAt, AnalyticsInventory Inventory,
    AnalyticsPeriod Current, AnalyticsPeriod Previous, AnalyticsDay[] Daily, PopularItem[] PopularQuizzes,
    PopularItem[] PopularCategories, AnalyticsHour[] PeakHours);
public sealed record OnlinePlayers(DateTime AsOf, int Rooms, int Games, int Players, int Hosts);

public interface IPlatformAnalytics
{
    Task<AnalyticsReport> ReportAsync(AnalyticsFilter filter, CancellationToken token);
    Task<OnlinePlayers> OnlineAsync(CancellationToken token);
}
