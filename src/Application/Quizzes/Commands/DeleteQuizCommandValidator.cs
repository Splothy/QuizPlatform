using FluentValidation;

namespace Application.Quizzes.Commands;

public sealed class DeleteQuizCommandValidator : AbstractValidator<DeleteQuizCommand>
{
    public DeleteQuizCommandValidator()
    {
        RuleFor(command => command.Id).NotEmpty();
    }
}
