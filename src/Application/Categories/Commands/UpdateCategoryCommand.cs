using Application.Categories.Exceptions;
using Application.Common.Interfaces.Repositories;
using Domain.Categories;
using LanguageExt;
using MediatR;
using static LanguageExt.Prelude;

namespace Application.Categories.Commands;

public sealed record UpdateCategoryCommand(Guid Id, string Name)
    : IRequest<Either<CategoryException, Category>>;

public sealed class UpdateCategoryCommandHandler(ICategoryRepository repository)
    : IRequestHandler<UpdateCategoryCommand, Either<CategoryException, Category>>
{
    public async Task<Either<CategoryException, Category>> Handle(
        UpdateCategoryCommand request,
        CancellationToken cancellationToken)
    {
        var id = new CategoryId(request.Id);

        try
        {
            var category = await repository.GetForUpdateAsync(id, cancellationToken);
            return await category.MatchAsync(
                Some: existing => RenameAsync(existing, request.Name, cancellationToken),
                None: () => Left<CategoryException, Category>(new CategoryNotFoundException(id)));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Left<CategoryException, Category>(new CategoryUnhandledException(exception));
        }
    }

    private async Task<Either<CategoryException, Category>> RenameAsync(
        Category category,
        string name,
        CancellationToken cancellationToken)
    {
        if (category.Name == name)
        {
            return Right<CategoryException, Category>(category);
        }

        var duplicate = await repository.GetByNameAsync(name, cancellationToken);
        if (duplicate.Match(Some: other => other.Id != category.Id, None: () => false))
        {
            return Left<CategoryException, Category>(new CategoryAlreadyExistsException(name));
        }

        category.Rename(name);
        return await repository.SaveRenameAsync(category, cancellationToken);
    }
}
