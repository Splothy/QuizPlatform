using Application.Categories.Exceptions;
using Domain.Categories;
using LanguageExt;

namespace Application.Common.Interfaces.Repositories;

public interface ICategoryRepository
{
    Task<Option<Category>> GetByNameAsync(string name, CancellationToken cancellationToken);

    Task<Option<Category>> GetForUpdateAsync(CategoryId id, CancellationToken cancellationToken);

    Task<bool> TryAddAsync(Category category, CancellationToken cancellationToken);

    Task<Either<CategoryException, Category>> SaveRenameAsync(Category category, CancellationToken cancellationToken);

    Task<Either<CategoryException, Unit>> DeleteAsync(CategoryId id, Guid? replacementId, CancellationToken cancellationToken);
}
