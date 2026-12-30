using Application.Common.Interfaces.Repositories;
using Application.Common.Interfaces.Services;
using Application.Quizzes.Exceptions;
using Domain.Quizzes;
using LanguageExt;
using static LanguageExt.Prelude;

namespace Application.Quizzes;

public sealed class QuizImageFileMutation(
    IQuizImageRepository repository,
    IFileStorage fileStorage,
    ITransactionRunner transactions)
{
    public Task<Either<QuizException, QuizImage>> ReplaceAsync(
        QuizId quizId, QuizImageId imageId, string originalName, long length, Stream content, CancellationToken cancellationToken)
        => ExecuteAsync(quizId, imageId, async (image, token) =>
        {
            var currentPath = QuizImageFilePath.For(image);
            image.ReplaceFile(originalName);
            image.SetSize(length);
            await repository.SaveReplacementAsync(image, token);

            return await fileStorage.StageReplacementAsync(currentPath, QuizImageFilePath.For(image), content, token);
        }, cancellationToken);

    public Task<Either<QuizException, QuizImage>> DeleteAsync(
        QuizId quizId, QuizImageId imageId, CancellationToken cancellationToken)
        => ExecuteAsync(quizId, imageId, async (image, token) =>
        {
            await repository.DeleteAsync(image, token);

            return fileStorage.StageDeletion(QuizImageFilePath.For(image), token);
        }, cancellationToken);

    private async Task<Either<QuizException, QuizImage>> ExecuteAsync(
        QuizId quizId,
        QuizImageId imageId,
        Func<QuizImage, CancellationToken, Task<IFileStorageChange>> stage,
        CancellationToken cancellationToken)
    {
        try
        {
            return await ExecuteWithFileChangeAsync(quizId, imageId, stage, cancellationToken);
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

    private async Task<Either<QuizException, QuizImage>> ExecuteWithFileChangeAsync(
        QuizId quizId,
        QuizImageId imageId,
        Func<QuizImage, CancellationToken, Task<IFileStorageChange>> stage,
        CancellationToken cancellationToken)
    {
        IFileStorageChange? pending = null;
        try
        {
            var result = await transactions.ExecuteAsync(async token =>
            {
                var image = await repository.GetForUpdateAsync(quizId, imageId, token);
                return await image.MatchAsync(
                    Some: async value =>
                    {
                        pending = await stage(value, token);
                        return Right<QuizException, QuizImage>(value);
                    },
                    None: () => Left<QuizException, QuizImage>(new QuizImageNotFoundException(quizId, imageId)));
            }, cancellationToken);

            if (result.IsRight)
            {
                pending?.Complete();
            }

            return result;
        }
        finally
        {
            pending?.Dispose();
        }
    }
}
