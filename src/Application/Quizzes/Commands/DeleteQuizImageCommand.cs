using Application.Quizzes.Exceptions;
using Domain.Quizzes;
using FluentValidation;
using LanguageExt;
using MediatR;
using static LanguageExt.Prelude;
using Unit = LanguageExt.Unit;

namespace Application.Quizzes.Commands;

public sealed record DeleteQuizImageCommand(Guid QuizId, Guid ImageId) : IRequest<Either<QuizException, Unit>>;

public sealed class DeleteQuizImageCommandHandler(QuizImageFileMutation mutation)
    : IRequestHandler<DeleteQuizImageCommand, Either<QuizException, Unit>>
{
    public async Task<Either<QuizException, Unit>> Handle(DeleteQuizImageCommand request, CancellationToken cancellationToken)
        => (await mutation.DeleteAsync(new QuizId(request.QuizId), new QuizImageId(request.ImageId), cancellationToken))
            .Map(_ => unit);
}

public sealed class DeleteQuizImageCommandValidator : AbstractValidator<DeleteQuizImageCommand>
{
    public DeleteQuizImageCommandValidator()
    {
        RuleFor(command => command.QuizId).NotEmpty();
        RuleFor(command => command.ImageId).NotEmpty();
    }
}
