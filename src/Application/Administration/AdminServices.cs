using Domain.Administration;

namespace Application.Administration;

public interface IAdminQueries
{
    Task<object> OverviewAsync(CancellationToken token);
    Task<object> ActiveGamesAsync(ListOptions options, CancellationToken token);
    Task<UserRow> UserAsync(Guid id, CancellationToken token);
    Task<Page<UserRow>> UsersAsync(ListOptions options, string? role, string? status, CancellationToken token);
    Task<object> QuizzesAsync(ListOptions options, Guid? ownerId, string? status, CancellationToken token);
    Task<object> CategoriesAsync(ListOptions options, bool? used, CancellationToken token);
    Task<Page<AuditEntry>> AuditAsync(ListOptions options, Guid? actorId, Guid? targetId, CancellationToken token);
}

public interface ISettingsService
{
    Task<SettingsInput> GetAsync(CancellationToken token);
    Task SaveAsync(SettingsInput input, CancellationToken token);
}

public interface IUserAdministration
{
    Task EditAsync(Guid id, ProfileInput input, CancellationToken token);
    Task BlockAsync(Guid id, BlockInput input, CancellationToken token);
    Task UnblockAsync(Guid id, CancellationToken token);
    Task DeleteAsync(Guid id, CancellationToken token);
    Task RestoreAsync(Guid id, CancellationToken token);
    Task LimitsAsync(Guid id, Limits limits, CancellationToken token);
}

public interface IAvatarCatalog
{
    Task<Page<AvatarItem>> ListAsync(ListOptions options, string? kind, bool manage, CancellationToken token);
    Task<Guid> SaveAsync(Guid? id, AvatarInput input, CancellationToken token);
    Task DeleteAsync(Guid id, CancellationToken token);
}

public interface ICategoryProposals
{
    Task<Guid> SubmitAsync(string name, CancellationToken token);
    Task<object> ListAsync(ListOptions options, string? status, bool mine, CancellationToken token);
    Task DecideAsync(Guid id, string decision, Guid? categoryId, string? reason, CancellationToken token);
}

public interface IModeration
{
    Task<Guid> SubmitAsync(ReportInput input, CancellationToken token);
    Task<object> ListAsync(ListOptions options, bool closed, CancellationToken token);
    Task ReviewAsync(Guid id, bool withdraw, CancellationToken token);
    Task DecideAsync(Guid id, Decision input, bool isReport, CancellationToken token);
}

public interface INotices
{
    Task<int> CountAsync(CancellationToken token);
    Task<object> ListAsync(ListOptions options, CancellationToken token);
    Task ReadAsync(Guid? id, CancellationToken token);
}
