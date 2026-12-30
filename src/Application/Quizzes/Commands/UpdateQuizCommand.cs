using Application.Common.Interfaces.Queries;
using Application.Common.Interfaces.Repositories;
using Application.Common.Interfaces.Services;
using Application.Quizzes.Exceptions;
using Domain.Categories;
using Domain.Quizzes;
using LanguageExt;
using MediatR;
using static LanguageExt.Prelude;

namespace Application.Quizzes.Commands;

public sealed record UpdateQuizCommand(
    Guid Id,
    string Title,
    string Description,
    IReadOnlyList<Guid> CategoryIds,
    QuizSettings? Settings) : IRequest<Either<QuizException, Quiz>>;

public sealed class UpdateQuizCommandHandler(
    IQuizRepository repository,
    ICategoryQueries categoryQueries,
    ITransactionRunner transactions) : IRequestHandler<UpdateQuizCommand, Either<QuizException, Quiz>>
{
    public async Task<Either<QuizException, Quiz>> Handle(
        UpdateQuizCommand request,
        CancellationToken cancellationToken)
    {
        try
        {
            return await transactions.ExecuteAsync(token => UpdateAsync(request, token), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is not Editor.EditorException)
        {
            return Left<QuizException, Quiz>(new QuizUnhandledException(exception));
        }
    }

    private async Task<Either<QuizException, Quiz>> UpdateAsync(
        UpdateQuizCommand request,
        CancellationToken cancellationToken)
    {
        var id = new QuizId(request.Id);
        var existing = await repository.GetForUpdateAsync(id, cancellationToken);

        return await existing.MatchAsync(
            Some: quiz => UpdateExistingAsync(quiz, request, cancellationToken),
            None: () => Left<QuizException, Quiz>(new QuizNotFoundException(id)));
    }

    private async Task<Either<QuizException, Quiz>> UpdateExistingAsync(
        Quiz quiz,
        UpdateQuizCommand request,
        CancellationToken cancellationToken)
    {
        if (quiz.Title != request.Title)
        {
            var conflictingQuiz = await repository.GetByTitleAsync(quiz.OwnerId, request.Title, cancellationToken);
            if (conflictingQuiz.IsSome)
            {
                return Left<QuizException, Quiz>(new QuizAlreadyExistsException(request.Title));
            }
        }

        var categoryIds = request.CategoryIds.Distinct().Select(id => new CategoryId(id)).ToArray();
        var existingIds = await categoryQueries.GetExistingIdsAsync(categoryIds, cancellationToken);
        var missingIds = categoryIds.Except(existingIds).ToArray();
        if (missingIds.Length > 0)
        {
            return Left<QuizException, Quiz>(new QuizCategoriesNotFoundException(missingIds));
        }

        quiz.UpdateDetails(request.Title, request.Description, request.Settings ?? QuizSettings.Empty());
        quiz.SyncCategories(categoryIds);

        if (!await repository.TrySaveUpdateAsync(quiz, cancellationToken))
        {
            return Left<QuizException, Quiz>(new QuizAlreadyExistsException(request.Title));
        }

        return Right<QuizException, Quiz>(quiz);
    }
}
