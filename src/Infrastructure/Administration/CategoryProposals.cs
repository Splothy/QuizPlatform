using Application.Administration;
using Application.Common.Interfaces.Services;
using Domain.Administration;
using Domain.Categories;
using Infrastructure.Identity;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Administration;

public sealed class CategoryProposals(ApplicationDbContext db, ICurrentAccount actor, AdminAudit audit, TimeProvider clock) : ICategoryProposals
{
    public async Task<Guid> SubmitAsync(string name, CancellationToken token)
    {
        var proposal = new CategoryProposal
        {
            Name = name.Trim(), NormalizedName = name.Trim().Normalize().ToUpperInvariant(),
            AuthorId = actor.Id, CreatedAt = clock.GetUtcNow().UtcDateTime
        };
        db.CategoryProposals.Add(proposal);
        await SaveAsync(token);
        return proposal.Id;
    }

    public async Task<object> ListAsync(ListOptions options, string? status, bool mine, CancellationToken token)
    {
        var query = db.CategoryProposals.AsNoTracking();
        if (mine) query = query.Where(p => p.AuthorId == actor.Id);
        else if (!actor.IsAdministrator) throw AdminException.Forbidden();
        if (status != null)
        {
            if (!Enum.TryParse<ProposalStatus>(status, true, out var state) || !Enum.IsDefined(state))
                throw AdminException.Invalid("Unknown proposal status.");
            query = query.Where(p => p.Status == state);
        }
        if (options.Search?.Trim() is { Length: > 0 } search)
            query = query.Where(p => p.NormalizedName.Contains(search.Normalize().ToUpperInvariant()));
        return await (options.Descending ? query.OrderByDescending(p => p.CreatedAt) : query.OrderBy(p => p.CreatedAt))
            .ThenBy(p => p.Id).Select(p => new
            {
                p.Id, p.Name, p.AuthorId, status = p.Status.ToString(), p.CategoryId, p.CreatedAt, p.ReviewedAt, p.Reason
            }).PageAsync(options, token);
    }

    public async Task DecideAsync(Guid id, string decision, Guid? categoryId, string? reason, CancellationToken token)
    {
        if (!actor.IsAdministrator) throw AdminException.Forbidden();
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var proposal = await db.CategoryProposals
            .FromSqlInterpolated($"SELECT * FROM category_proposals WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(token) ?? throw AdminException.Missing();
        if (proposal.Status != ProposalStatus.Pending) throw AdminException.Conflict("Already reviewed.");

        ProposalStatus status;
        switch (decision)
        {
            case "approve" when categoryId == null:
                if (await db.Categories.AnyAsync(c => c.Name.Trim().ToUpper() == proposal.NormalizedName, token))
                    throw AdminException.Conflict("Category exists. Merge the proposal instead.");
                var category = Category.New(CategoryId.New(), proposal.Name);
                db.Categories.Add(category);
                categoryId = category.Id.Value;
                status = ProposalStatus.Approved;
                break;
            case "merge" when categoryId is { } target:
                if (!await db.Categories.FromSqlInterpolated($"SELECT * FROM categories WHERE id = {target} FOR KEY SHARE")
                    .AnyAsync(token)) throw AdminException.Missing();
                status = ProposalStatus.Merged;
                break;
            case "reject" when categoryId == null:
                status = ProposalStatus.Rejected;
                break;
            default:
                throw AdminException.Invalid("Choose approve, merge with a category, or reject.");
        }

        proposal.Decide(status, categoryId, reason, clock.GetUtcNow().UtcDateTime);
        audit.Record("proposal." + decision, id, categoryId?.ToString() ?? reason);
        await SaveAsync(token);
        await tx.CommitAsync(token);
    }

    private async Task SaveAsync(CancellationToken token)
    {
        try { await db.SaveChangesAsync(token); }
        catch (DbUpdateException e) when (AccountRegistration.IsDuplicate(e))
        {
            throw AdminException.Conflict("Category or pending proposal already exists.");
        }
    }
}
