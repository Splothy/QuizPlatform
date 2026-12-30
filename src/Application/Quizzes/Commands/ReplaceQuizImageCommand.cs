using Application.Quizzes.Exceptions;
using Domain.Quizzes;
using FluentValidation;
using LanguageExt;
using MediatR;

namespace Application.Quizzes.Commands;

public sealed record ReplaceQuizImageCommand(Guid QuizId, Guid ImageId, string OriginalName, long Length, Stream Content)
    : IRequest<Either<QuizException, QuizImage>>;

public sealed class ReplaceQuizImageCommandHandler(QuizImageFileMutation mutation)
    : IRequestHandler<ReplaceQuizImageCommand, Either<QuizException, QuizImage>>
{
    public Task<Either<QuizException, QuizImage>> Handle(ReplaceQuizImageCommand request, CancellationToken cancellationToken)
        => mutation.ReplaceAsync(new QuizId(request.QuizId), new QuizImageId(request.ImageId),
            request.OriginalName, request.Length, request.Content, cancellationToken);
}

public sealed class ReplaceQuizImageCommandValidator : AbstractValidator<ReplaceQuizImageCommand>
{
    public ReplaceQuizImageCommandValidator()
    {
        RuleFor(command => command.QuizId).NotEmpty();
        RuleFor(command => command.ImageId).NotEmpty();
        RuleFor(command => command.OriginalName).Cascade(CascadeMode.Stop).NotEmpty()
            .Must(QuizImageFilePath.HasSafeExtension).WithMessage("The file extension must be alphanumeric.");
        RuleFor(command => command.Length).InclusiveBetween(1L, (long)Domain.Quizzes.Editor.QuizLimits.UploadBytes);
        RuleFor(command => command.Content).NotNull();
    }
}
