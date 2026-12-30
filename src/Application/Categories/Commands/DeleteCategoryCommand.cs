using Application.Categories.Exceptions;
using Application.Common.Interfaces.Repositories;
using Domain.Categories;
using LanguageExt;
using MediatR;
using static LanguageExt.Prelude;
using Unit = LanguageExt.Unit;

namespace Application.Categories.Commands;

public sealed record DeleteCategoryCommand(Guid Id, Guid? ReplacementId = null) : IRequest<Either<CategoryException, Unit>>;

public sealed class DeleteCategoryCommandHandler(ICategoryRepository repository)
    : IRequestHandler<DeleteCategoryCommand, Either<CategoryException, Unit>>
{
    public async Task<Either<CategoryException, Unit>> Handle(
        DeleteCategoryCommand request,
        CancellationToken cancellationToken)
    {
        try
        {
            return await repository.DeleteAsync(new CategoryId(request.Id), request.ReplacementId, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Left<CategoryException, Unit>(new CategoryUnhandledException(exception));
        }
    }
}
