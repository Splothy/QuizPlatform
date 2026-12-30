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

public sealed record CreateQuizCommand(
    string Title,
    string Description,
    IReadOnlyList<Guid> CategoryIds,
    QuizSettings Settings,
    IReadOnlyList<CreateQuestionInput>? Questions = null) : IRequest<Either<QuizException, Quiz>>;

public sealed record CreateQuestionInput(string Text, IReadOnlyList<CreateAnswerInput> Answers);

public sealed record CreateAnswerInput(string Text, bool IsCorrect);

public sealed class CreateQuizCommandHandler(
    IQuizRepository repository,
    ICurrentAccount account,
    ICategoryQueries categoryQueries,
    INotificationService notifications) : IRequestHandler<CreateQuizCommand, Either<QuizException, Quiz>>
{
    public async Task<Either<QuizException, Quiz>> Handle(
        CreateQuizCommand request,
        CancellationToken cancellationToken)
    {
        try
        {
            var existing = await repository.GetByTitleAsync(account.Id, request.Title, cancellationToken);

            return await existing.MatchAsync(
                Some: _ => Left<QuizException, Quiz>(new QuizAlreadyExistsException(request.Title)),
                None: () => CreateQuizAsync(request, cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (QuizLimitException exception)
        {
            return Left<QuizException, Quiz>(exception);
        }
        catch (Exception exception) when (exception is not Editor.EditorException)
        {
            return Left<QuizException, Quiz>(new QuizUnhandledException(exception));
        }
    }

    private async Task<Either<QuizException, Quiz>> CreateQuizAsync(
        CreateQuizCommand request,
        CancellationToken cancellationToken)
    {
        var categoryIds = request.CategoryIds.Distinct().Select(id => new CategoryId(id)).ToArray();
        var existingIds = await categoryQueries.GetExistingIdsAsync(categoryIds, cancellationToken);
        var missingIds = categoryIds.Except(existingIds).ToArray();
        if (missingIds.Length > 0)
        {
            return Left<QuizException, Quiz>(new QuizCategoriesNotFoundException(missingIds));
        }

        var quiz = Quiz.New(QuizId.New(), request.Title, request.Description, request.Settings, account.Id);
        foreach (var categoryId in categoryIds)
        {
            quiz.AddCategory(categoryId);
        }

        foreach (var input in request.Questions ?? [])
        {
            var question = quiz.AddQuestion(input.Text.Trim());
            foreach (var answer in input.Answers)
            {
                question.AddAnswer(answer.Text.Trim(), answer.IsCorrect);
            }
        }

        if (!await repository.TryAddAsync(quiz, cancellationToken))
        {
            return Left<QuizException, Quiz>(new QuizAlreadyExistsException(request.Title));
        }

        await notifications.NotifyQuizCreatedAsync(quiz.Id, quiz.Title, cancellationToken);
        return Right<QuizException, Quiz>(quiz);
    }
}
