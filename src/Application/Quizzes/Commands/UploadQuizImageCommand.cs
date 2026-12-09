using Application.Quizzes.Exceptions;
using Domain.Quizzes;
using MediatR;
using LanguageExt;

namespace Application.Quizzes.Commands;

public sealed record UploadQuizImageCommand(
    Guid QuizId,
    string OriginalName,
    long Length,
    Stream Content
): IRequest<Either<QuizException, QuizImage>>;
