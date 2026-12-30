using Application.Administration;
using Application.Common.Interfaces.Services;
using Domain.Administration;
using Infrastructure.Identity;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Administration;

public sealed class AvatarCatalog(ApplicationDbContext db, ICurrentAccount actor, AdminAudit audit) : IAvatarCatalog
{
    public Task<Page<AvatarItem>> ListAsync(ListOptions options, string? kind, bool manage, CancellationToken token)
    {
        var query = db.AvatarItems.AsNoTracking();
        if (!manage || !actor.IsAdministrator) query = query.Where(i => i.Enabled);
        if (kind != null) query = query.Where(i => i.Kind == kind);
        if (options.Search?.Trim() is { Length: > 0 } search)
            query = query.Where(i => i.Name.ToLower().Contains(search.ToLowerInvariant()));
        return (options.Descending ? query.OrderByDescending(i => i.Name) : query.OrderBy(i => i.Name))
            .ThenBy(i => i.Id).PageAsync(options, token);
    }

    public async Task<Guid> SaveAsync(Guid? id, AvatarInput input, CancellationToken token)
    {
        if (!actor.IsAdministrator) throw AdminException.Forbidden();
        var item = new AvatarItem { Name = input.Name.Trim(), AssetKey = input.AssetKey, Kind = input.Kind,
            Enabled = input.Enabled };
        if (id.HasValue)
        {
            item = await db.AvatarItems.SingleOrDefaultAsync(i => i.Id == id, token) ?? throw AdminException.Missing();
            item.Name = input.Name.Trim();
            item.AssetKey = input.AssetKey;
            item.Kind = input.Kind;
            item.Enabled = input.Enabled;
        }
        else db.AvatarItems.Add(item);
        audit.Record(id.HasValue ? "avatar.update" : "avatar.create", item.Id, item.AssetKey);
        try { await db.SaveChangesAsync(token); }
        catch (DbUpdateException e) when (AccountRegistration.IsDuplicate(e))
        {
            throw AdminException.Conflict("Asset key already exists.");
        }
        return item.Id;
    }

    public async Task DeleteAsync(Guid id, CancellationToken token)
    {
        if (!actor.IsAdministrator) throw AdminException.Forbidden();
        var item = await db.AvatarItems.SingleOrDefaultAsync(i => i.Id == id, token) ?? throw AdminException.Missing();
        db.AvatarItems.Remove(item);
        audit.Record("avatar.delete", id, item.AssetKey);
        await db.SaveChangesAsync(token);
    }
}
