using Application.Common.Interfaces.Repositories;
using Application.Quizzes.Exceptions;
using Domain.Quizzes;
using LanguageExt;
using MediatR;
using static LanguageExt.Prelude;
using Unit = LanguageExt.Unit;

namespace Application.Quizzes.Commands;

public sealed record DeleteQuizCommand(Guid Id) : IRequest<Either<QuizException, Unit>>;

public sealed class DeleteQuizCommandHandler(IQuizRepository repository)
    : IRequestHandler<DeleteQuizCommand, Either<QuizException, Unit>>
{
    public async Task<Either<QuizException, Unit>> Handle(
        DeleteQuizCommand request,
        CancellationToken cancellationToken)
    {
        var id = new QuizId(request.Id);

        try
        {
            return await repository.DeleteAsync(id, cancellationToken)
                ? Right<QuizException, Unit>(unit)
                : Left<QuizException, Unit>(new QuizNotFoundException(id));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Left<QuizException, Unit>(new QuizUnhandledException(exception));
        }
    }
}
