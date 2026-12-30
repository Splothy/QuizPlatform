using Application.Categories.Exceptions;
using Application.Common.Interfaces.Queries;
using Application.Common.Interfaces.Repositories;
using Application.Common.Interfaces.Services;
using Domain.Categories;
using Infrastructure.Administration;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static LanguageExt.Prelude;

namespace Infrastructure.Persistence.Repositories;

public sealed class CategoryRepository(ApplicationDbContext context, ICurrentAccount account, AdminAudit audit) : ICategoryRepository, ICategoryQueries
{
    public async Task<IReadOnlyList<Category>> GetAllAsync(CancellationToken cancellationToken)
        => await CategoriesWithQuizzes()
            .OrderBy(category => category.Name)
            .ToListAsync(cancellationToken);

    public async Task<Option<Category>> GetByIdAsync(CategoryId id, CancellationToken cancellationToken)
    {
        var category = await CategoriesWithQuizzes()
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

        return category ?? Option<Category>.None;
    }

    private IQueryable<Category> CategoriesWithQuizzes()
        => context.Categories.AsNoTracking()
            .Include(category => category.QuizCategories
                .Where(link => link.Quiz!.DeletedAt == null && (account.IsAdministrator || link.Quiz.OwnerId == account.Id)))
            .ThenInclude(link => link.Quiz);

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

    public async Task<Option<Category>> GetForUpdateAsync(CategoryId id, CancellationToken cancellationToken)
    {
        var category = await context.Categories.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

        return category ?? Option<Category>.None;
    }

    public async Task<bool> TryAddAsync(Category category, CancellationToken cancellationToken)
    {
        var entry = context.Categories.Add(category);
        audit.Record("category.create", category.Id.Value, category.Name);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (IsNameConflict(exception))
        {
            entry.State = EntityState.Detached;
            return false;
        }
    }

    public async Task<Either<CategoryException, Category>> SaveRenameAsync(
        Category category, CancellationToken cancellationToken)
    {
        try
        {
            audit.Record("category.rename", category.Id.Value, category.Name);
            await context.SaveChangesAsync(cancellationToken);
            return Right<CategoryException, Category>(category);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Left<CategoryException, Category>(new CategoryNotFoundException(category.Id));
        }
        catch (DbUpdateException exception) when (IsNameConflict(exception))
        {
            return Left<CategoryException, Category>(new CategoryAlreadyExistsException(category.Name));
        }
    }

    public async Task<Either<CategoryException, Unit>> DeleteAsync(
        CategoryId id, Guid? replacementId, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // Lock both categories in stable order, including when two transfers run in opposite directions.
            var ids = replacementId.HasValue ? new[] { id.Value, replacementId.Value } : new[] { id.Value };
            var locked = await context.Categories.FromSqlInterpolated(
                $"SELECT * FROM categories WHERE id = ANY({ids}) ORDER BY id FOR UPDATE")
                .AsNoTracking().ToListAsync(cancellationToken);
            if (!locked.Any(c => c.Id == id))
                return Left<CategoryException, Unit>(new CategoryNotFoundException(id));

            if (replacementId == null && await context.QuizVersions.AnyAsync(
                    v => v.Payload != null && v.CategoryIds.Contains(id.Value), cancellationToken))
                return Left<CategoryException, Unit>(new CategoryInUseException(id));

            if (replacementId is { } target)
            {
                if (target == id.Value || !locked.Any(c => c.Id.Value == target))
                    return Left<CategoryException, Unit>(new CategoryNotFoundException(new CategoryId(target)));

                await context.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO quiz_categories (quiz_id, category_id)
                    SELECT quiz_id, {target} FROM quiz_categories WHERE category_id = {id.Value}
                    ON CONFLICT (quiz_id, category_id) DO NOTHING
                    """, cancellationToken);
                await context.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE quiz_workspaces SET revision = revision + 1
                    WHERE quiz_id IN (SELECT quiz_id FROM quiz_categories WHERE category_id = {id.Value});
                    UPDATE quiz_versions SET category_ids =
                        ARRAY(SELECT DISTINCT unnest(array_replace(category_ids, {id.Value}, {target})))
                    WHERE {id.Value} = ANY(category_ids);
                    """, cancellationToken);
                await context.QuizCategories.Where(link => link.CategoryId == id).ExecuteDeleteAsync(cancellationToken);
            }

            await context.Categories.Where(c => c.Id == id).ExecuteDeleteAsync(cancellationToken);
            audit.Record("category.delete", id.Value, replacementId?.ToString());
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Right<CategoryException, Unit>(unit);
        }
        catch (PostgresException exception) when (exception is
        {
            SqlState: PostgresErrorCodes.RestrictViolation or PostgresErrorCodes.ForeignKeyViolation,
            ConstraintName: "fk_quiz_categories_categories_category_id"
        })
        {
            return Left<CategoryException, Unit>(new CategoryInUseException(id));
        }
    }

    private static bool IsNameConflict(DbUpdateException exception)
        => exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "ix_categories_name"
        };
}
