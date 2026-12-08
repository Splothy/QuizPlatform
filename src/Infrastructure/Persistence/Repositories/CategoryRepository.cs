using Application.Common.Interfaces.Queries;
using Application.Common.Interfaces.Repositories;
using Domain.Categories;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Infrastructure.Persistence.Repositories;

public sealed class CategoryRepository(ApplicationDbContext context) : ICategoryRepository, ICategoryQueries
{
    public async Task<Option<Category>> GetByIdAsync(CategoryId id, CancellationToken cancellationToken)
    {
        var category = await context.Categories.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

        return category ?? Option<Category>.None;
    }

    public async Task<Option<Category>> GetByNameAsync(string name, CancellationToken cancellationToken)
    {
        var category = await context.Categories.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Name == name, cancellationToken);

        return category ?? Option<Category>.None;
    }

    public async Task<IReadOnlyList<CategoryId>> GetExistingIdsAsync(
        CategoryId[] ids,
        CancellationToken cancellationToken)
        => await context.Categories
            .Where(category => ids.Contains(category.Id))
            .Select(category => category.Id)
            .ToListAsync(cancellationToken);

    public async Task<bool> TryAddAsync(Category category, CancellationToken cancellationToken)
    {
        var entry = context.Categories.Add(category);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "ix_categories_name"
        })
        {
            entry.State = EntityState.Detached;
            return false;
        }
    }
}
