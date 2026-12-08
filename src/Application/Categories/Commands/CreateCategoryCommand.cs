using Application.Categories.Exceptions;
using Application.Common.Interfaces.Repositories;
using Domain.Categories;
using LanguageExt;
using MediatR;
using static LanguageExt.Prelude;

namespace Application.Categories.Commands;

public sealed record CreateCategoryCommand(string Name)
    : IRequest<Either<CategoryException, Category>>;

public sealed class CreateCategoryCommandHandler(ICategoryRepository repository)
    : IRequestHandler<CreateCategoryCommand, Either<CategoryException, Category>>
{
    public async Task<Either<CategoryException, Category>> Handle(
        CreateCategoryCommand request,
        CancellationToken cancellationToken)
    {
        try
        {
            var existing = await repository.GetByNameAsync(request.Name, cancellationToken);

            return await existing.MatchAsync(
                Some: _ => Left<CategoryException, Category>(new CategoryAlreadyExistsException(request.Name)),
                None: () => CreateCategoryAsync(request.Name, cancellationToken));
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

    private async Task<Either<CategoryException, Category>> CreateCategoryAsync(
        string name,
        CancellationToken cancellationToken)
    {
        var category = Category.New(CategoryId.New(), name);
        if (!await repository.TryAddAsync(category, cancellationToken))
        {
            return Left<CategoryException, Category>(new CategoryAlreadyExistsException(name));
        }

        return Right<CategoryException, Category>(category);
    }
}
