using Application.Common.Interfaces.Repositories;
using Application.Common.Interfaces.Services;
using Application.Quizzes.Exceptions;
using Domain.Quizzes;
using FluentValidation;
using FluentValidation.Results;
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
        var extension = Path.GetExtension(request.OriginalName.Replace('\\', '/'));
        if (extension.Skip(1).Any(character => !char.IsAsciiLetterOrDigit(character)))
        {
            throw new ValidationException(
                [new ValidationFailure(nameof(request.OriginalName), "The file extension must be alphanumeric.")]);
        }

        try
        {
            return await transactions.ExecuteAsync(token => UploadAsync(request, extension, token), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Left<QuizException, QuizImage>(new QuizUnhandledException(exception));
        }
    }

    private async Task<Either<QuizException, QuizImage>> UploadAsync(
        UploadQuizImageCommand request,
        string extension,
        CancellationToken cancellationToken)
    {
        var quizId = new QuizId(request.QuizId);
        if (!await repository.IsThereAQuizAnIdAsync(quizId, cancellationToken))
        {
            return Left<QuizException, QuizImage>(new QuizNotFoundException(quizId));
        }

        var image = QuizImage.New(QuizImageId.New(), request.OriginalName, quizId);
        var relativePath = $"{quizId}/{image.Id}{extension}";

        if (!await repository.SaveQuizImageAsync(image, cancellationToken))
        {
            return Left<QuizException, QuizImage>(
                new QuizUnhandledException(new InvalidOperationException("The quiz image record was not saved.")));
        }

        await fileStorage.SaveAsync(relativePath, request.Content, cancellationToken);

        return Right<QuizException, QuizImage>(image);
    }
}
