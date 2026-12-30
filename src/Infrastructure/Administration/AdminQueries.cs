using Application.Administration;
using Domain.Administration;
using Infrastructure.Identity;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Administration;

internal static class Paging
{
    public static async Task<Page<T>> PageAsync<T>(this IQueryable<T> query, ListOptions options, CancellationToken token,
        int? knownTotal = null)
    {
        var total = knownTotal ?? await query.CountAsync(token);
        if ((options.Page - 1) * options.PageSize >= total)
            return new([], total, options.Page, options.PageSize);
        var items = await query.Skip((options.Page - 1) * options.PageSize).Take(options.PageSize).ToListAsync(token);
        return new(items, total, options.Page, options.PageSize);
    }
}

public sealed class AdminQueries(ApplicationDbContext db, TimeProvider clock) : IAdminQueries
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<object> OverviewAsync(CancellationToken token)
    {
        var now = Now;
        return new
        {
            liveGames = await db.LiveRooms.CountAsync(r => r.EndedAt == null, token),
            users = await db.Users.CountAsync(u => u.DeletedAt == null && u.EmailConfirmed, token),
            blockedUsers = await db.Users.CountAsync(u => u.DeletedAt == null && u.BlockedUntil > now, token),
            quizzes = await db.Quizzes.CountAsync(q => q.DeletedAt == null, token),
            pendingCategories = await db.CategoryProposals.CountAsync(p => p.Status == ProposalStatus.Pending, token),
            pendingReviews = await db.Quizzes.CountAsync(q => q.DeletedAt == null && q.ReviewRequestedAt != null, token)
        };
    }

    public async Task<object> ActiveGamesAsync(ListOptions options, CancellationToken token)
        => await db.LiveRooms.Where(r => r.EndedAt == null).OrderBy(r => r.Id)
            .Select(r => new
            {
                r.Id, r.HostId, phase = r.Phase.ToString(), r.Capacity, r.PausedAt, r.StartedAt,
                host = db.Users.Where(u => u.Id == r.HostId).Select(u => u.Nickname).FirstOrDefault(),
                title = (from run in db.PlayRuns join quiz in db.Quizzes on run.QuizId equals quiz.Id
                         where run.Id == r.Id select quiz.Title).FirstOrDefault(),
                players = db.LiveSeats.Count(s => s.RunId == r.Id && !s.Removed && !s.Blocked)
            }).PageAsync(options, token);

    private sealed class UserWithRole
    {
        public required Account User { get; init; }
        public required string Role { get; init; }
    }

    private IQueryable<UserWithRole> Users()
        => from u in db.Users.AsNoTracking()
           join link in db.UserRoles on u.Id equals link.UserId
           join role in db.Roles on link.RoleId equals role.Id
           where u.EmailConfirmed && !(u.DeletedAt <= Now.AddDays(-30))
           select new UserWithRole { User = u, Role = role.Name! };

    private IQueryable<UserRow> Project(IQueryable<UserWithRole> rows)
    {
        var now = Now;
        return rows.Select(r => new UserRow(r.User.Id, r.User.Email, r.User.FirstName, r.User.LastName,
            r.User.Nickname, r.User.ProfileType.ToString(), r.Role, r.User.TwoFactorEnabled,
            r.User.BlockedUntil > now ? r.User.BlockedUntil : null, r.User.BlockQuizzes && r.User.BlockedUntil > now,
            r.User.DeletedAt, db.Quizzes.Count(q => q.OwnerId == r.User.Id && !(q.DeletedAt <= now.AddDays(-1))),
            new Limits(r.User.QuizLimit, r.User.QuestionLimit, r.User.StorageMb, r.User.PlayerLimit)));
    }

    public async Task<UserRow> UserAsync(Guid id, CancellationToken token)
        => await Project(Users().Where(r => r.User.Id == id)).SingleOrDefaultAsync(token) ?? throw AdminException.Missing();

    public Task<Page<UserRow>> UsersAsync(ListOptions options, string? role, string? status, CancellationToken token)
    {
        var query = Users();
        var now = Now;
        if (options.Search?.Trim() is { Length: > 0 } search)
        {
            var term = search.ToLowerInvariant();
            query = query.Where(r => r.User.Nickname.ToLower().Contains(term) || r.User.Email!.ToLower().Contains(term) ||
                r.User.FirstName.ToLower().Contains(term) || r.User.LastName.ToLower().Contains(term));
        }
        if (role != null) query = query.Where(r => r.Role == role);
        query = status switch
        {
            "deleted" => query.Where(r => r.User.DeletedAt != null),
            "blocked" => query.Where(r => r.User.DeletedAt == null && r.User.BlockedUntil > now),
            "active" => query.Where(r => r.User.DeletedAt == null && !(r.User.BlockedUntil > now)),
            null => query,
            _ => throw AdminException.Invalid("Unknown account state.")
        };
        var ordered = options.Descending ? query.OrderByDescending(r => r.User.Nickname) : query.OrderBy(r => r.User.Nickname);
        return Project(ordered.ThenBy(r => r.User.Id)).PageAsync(options, token);
    }

    public async Task<object> QuizzesAsync(ListOptions options, Guid? ownerId, string? status, CancellationToken token)
    {
        var now = Now;
        var query = from q in db.Quizzes.AsNoTracking()
                    join owner in db.Users on q.OwnerId equals owner.Id
                    join w in db.QuizWorkspaces on q.Id equals w.QuizId into work
                    from w in work.DefaultIfEmpty()
                    select new { Quiz = q, Title = w.DisplayTitle ?? q.Title, Workspace = w, owner.Nickname, OwnerBlocked = owner.BlockQuizzes && owner.BlockedUntil > now };
        if (ownerId != null) query = query.Where(x => x.Quiz.OwnerId == ownerId);
        if (options.Search?.Trim() is { Length: > 0 } search)
        {
            var term = search.ToLowerInvariant();
            query = query.Where(x => x.Title.ToLower().Contains(term) || x.Nickname.ToLower().Contains(term));
        }
        query = status switch
        {
            "trash" => query.Where(x => x.Quiz.DeletedAt != null && x.Quiz.DeletedAt > now.AddDays(-1)),
            "blocked" => query.Where(x => x.Quiz.DeletedAt == null && (x.OwnerBlocked || x.Quiz.IsBlocked)),
            "copies" => query.Where(x => x.Quiz.DeletedAt == null && x.Workspace.NeedsModeration),
            "review" => query.Where(x => x.Quiz.DeletedAt == null && x.Quiz.ReviewRequestedAt != null),
            "hidden" => query.Where(x => x.Quiz.DeletedAt == null && x.Quiz.IsHidden),
            null => query.Where(x => x.Quiz.DeletedAt == null),
            _ => throw AdminException.Invalid("Unknown quiz state.")
        };
        return await (options.Descending ? query.OrderByDescending(x => x.Title) : query.OrderBy(x => x.Title))
            .ThenBy(x => x.Quiz.Id).Select(x => new
            {
                id = x.Quiz.Id.Value, x.Title, x.Quiz.OwnerId, x.Nickname, x.Quiz.IsDraft,
                x.Quiz.IsBlocked, x.OwnerBlocked, x.Quiz.IsHidden, x.Quiz.ReviewRequestedAt,
                x.Quiz.DeletedAt, x.Quiz.DeletedWithOwner, needsModeration = x.Workspace != null && x.Workspace.NeedsModeration,
                questionCount = x.Workspace == null ? x.Quiz.Questions.Count : x.Workspace.QuestionCount
            }).PageAsync(options, token);
    }

    public async Task<object> CategoriesAsync(ListOptions options, bool? used, CancellationToken token)
    {
        var query = db.Categories.AsNoTracking();
        if (used.HasValue) query = query.Where(c => c.QuizCategories.Any() == used.Value);
        if (options.Search?.Trim() is { Length: > 0 } search)
            query = query.Where(c => c.Name.ToLower().Contains(search.ToLowerInvariant()));
        return await (options.Descending ? query.OrderByDescending(c => c.Name) : query.OrderBy(c => c.Name))
            .ThenBy(c => c.Id).Select(c => new { id = c.Id.Value, c.Name, quizzes = c.QuizCategories.Count })
            .PageAsync(options, token);
    }

    public Task<Page<AuditEntry>> AuditAsync(ListOptions options, Guid? actorId, Guid? targetId, CancellationToken token)
    {
        var query = db.AuditEntries.AsNoTracking();
        if (actorId != null) query = query.Where(e => e.ActorId == actorId);
        if (targetId != null) query = query.Where(e => e.TargetId == targetId);
        if (options.Search?.Trim() is { Length: > 0 } search)
            query = query.Where(e => e.Action.ToLower().Contains(search.ToLowerInvariant()));
        return (options.Descending ? query.OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)
            : query.OrderBy(e => e.CreatedAt).ThenBy(e => e.Id)).PageAsync(options, token);
    }
}
