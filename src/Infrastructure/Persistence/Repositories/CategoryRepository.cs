using Application.Categories.Exceptions;
using Application.Common.Interfaces.Queries;
using Application.Common.Interfaces.Repositories;
using Domain.Categories;
using LanguageExt;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static LanguageExt.Prelude;

namespace Infrastructure.Persistence.Repositories;

public sealed class CategoryRepository(ApplicationDbContext context) : ICategoryRepository, ICategoryQueries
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
            .Include(category => category.QuizCategories)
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

    public async Task<Either<CategoryException, Unit>> DeleteAsync(CategoryId id, CancellationToken cancellationToken)
    {
        try
        {
            var deletedRows = await context.Categories
                .Where(category => category.Id == id)
                .ExecuteDeleteAsync(cancellationToken);

            return deletedRows > 0
                ? Right<CategoryException, Unit>(unit)
                : Left<CategoryException, Unit>(new CategoryNotFoundException(id));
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
