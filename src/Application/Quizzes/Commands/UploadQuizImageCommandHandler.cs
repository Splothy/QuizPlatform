using Application.Common.Interfaces.Repositories;
using Application.Common.Interfaces.Services;
using Application.Quizzes.Exceptions;
using Domain.Quizzes;
using LanguageExt;
using MediatR;
using static LanguageExt.Prelude;

namespace Application.Quizzes.Commands;

public sealed class UploadQuizImageCommandHandler(
    IQuizRepository repository,
    IFileStorage fileStorage,
    ITransactionRunner transactions) : IRequestHandler<UploadQuizImageCommand, Either<QuizException, QuizImage>>
{
    public async Task<Either<QuizException, QuizImage>> Handle(
        UploadQuizImageCommand request,
        CancellationToken cancellationToken)
    {
        try
        {
            return await transactions.ExecuteAsync(token => UploadAsync(request, token), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (QuizLimitException exception)
        {
            return Left<QuizException, QuizImage>(exception);
        }
        catch (Exception exception)
        {
            return Left<QuizException, QuizImage>(new QuizUnhandledException(exception));
        }
    }

    private async Task<Either<QuizException, QuizImage>> UploadAsync(
        UploadQuizImageCommand request,
        CancellationToken cancellationToken)
    {
        var quizId = new QuizId(request.QuizId);
        if (!await repository.CanUploadAsync(quizId, cancellationToken))
        {
            return Left<QuizException, QuizImage>(new QuizNotFoundException(quizId));
        }

        var image = QuizImage.New(QuizImageId.New(), request.OriginalName, quizId);

        image.SetSize(request.Length);
        if (!await repository.SaveQuizImageAsync(image, cancellationToken))
        {
            return Left<QuizException, QuizImage>(
                new QuizUnhandledException(new InvalidOperationException("The quiz image record was not saved.")));
        }

        await fileStorage.SaveAsync(QuizImageFilePath.For(image), request.Content, cancellationToken);

        return Right<QuizException, QuizImage>(image);
    }
}
