using Application.Administration;

namespace Application.Quizzes.Play;

public interface IPlayReports
{
    Task<object> BoardAsync(Guid scope, bool catalog, Player player, ListOptions options,
        CancellationToken token);
    Task<object> ResultAsync(Guid id, Player player, bool report, CancellationToken token);
    Task<object> StatisticsAsync(Guid id, int? variant, Guid? runId, Player player,
        ListOptions options, CancellationToken token);
    Task<object> RunsAsync(Guid id, Player player, ListOptions options, CancellationToken token);
    Task<object> DistributionForOwnerAsync(Guid id, Player player, CancellationToken token);
    Task<object> HistoryAsync(Guid id, Player player, ListOptions options, CancellationToken token);
    Task<object> MineAsync(Player player, ListOptions options, CancellationToken token);
}

public interface IPlayRuns
{
    Task<object> ConfigureAsync(Guid id, CreateRun input, bool catalog, bool check,
        CancellationToken token);
    Task<object> ManageAsync(Guid id, RunAction action, CancellationToken token);
    Task ScheduleAsync(Guid id, Guid questionId, DateTimeOffset? close, CancellationToken token);
    Task GrantAsync(Guid id, Guid participant, int count, CancellationToken token);
}

public interface IPlayEntry
{
    Task<object> RulesAsync(Player player, Guid? quiz, JoinRun? input, CancellationToken token);
}
