using Domain.Categories;
using LanguageExt;

namespace Application.Common.Interfaces.Repositories;

public interface ICategoryRepository
{
    Task<Option<Category>> GetByNameAsync(string name, CancellationToken cancellationToken);

    Task<bool> TryAddAsync(Category category, CancellationToken cancellationToken);
}
