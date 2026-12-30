using Application.Administration;
using Application.Common.Interfaces.Services;
using Infrastructure.Editor;
using Domain.Administration;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Administration;

public sealed class Notices(ApplicationDbContext db, ICurrentAccount actor, TimeProvider clock,
    PublicationAccess access) : INotices
{
    private IQueryable<UserNotice> Mine(DateTime now)
        => db.Notices.Where(n => n.AccountId == actor.Id && n.ExpiresAt > now);

    public Task<int> CountAsync(CancellationToken token)
        => Mine(clock.GetUtcNow().UtcDateTime).CountAsync(n => n.ReadAt == null, token);

    public async Task<object> ListAsync(ListOptions options, CancellationToken token)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var visible = access.Visible(false);
        // Права та місце квізу могли змінитися після рішення модератора.
        return await Mine(now).OrderByDescending(n => n.CreatedAt).ThenBy(n => n.Id)
            .Select(n => new
            {
                n.Id, n.Message, n.CreatedAt, n.ReadAt,
                target = db.Quizzes.Where(q => q.Id == n.QuizId &&
                        (q.OwnerId == actor.Id && (q.DeletedAt == null || q.DeletedAt > now.AddDays(-1)) ||
                         visible.Any(v => v.QuizId == q.Id)))
                    .Select(q => new
                    {
                        quizId = q.Id.Value,
                        destination = q.OwnerId != actor.Id ? "public" : q.DeletedAt == null ? "library" : "trash"
                    }).FirstOrDefault()
            }).PageAsync(options, token);
    }

    public async Task ReadAsync(Guid? id, CancellationToken token)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var query = Mine(now);
        if (id.HasValue) query = query.Where(n => n.Id == id);
        var updated = await query.Where(n => n.ReadAt == null).ExecuteUpdateAsync(set =>
            set.SetProperty(n => n.ReadAt, now).SetProperty(n => n.ExpiresAt, now.AddDays(7)), token);
        if (id.HasValue && updated == 0 && !await query.AnyAsync(token)) throw AdminException.Missing();
    }
}
