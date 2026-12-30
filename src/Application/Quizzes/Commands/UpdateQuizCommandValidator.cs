using Domain.Quizzes.Editor;
using FluentValidation;

namespace Application.Quizzes.Commands;

public sealed class UpdateQuizCommandValidator : AbstractValidator<UpdateQuizCommand>
{
    public UpdateQuizCommandValidator()
    {
        RuleFor(command => command.Id).NotEmpty();
        RuleFor(command => command.Title).Cascade(CascadeMode.Stop).NotEmpty().Length(3, QuizLimits.Title);
        RuleFor(command => command.Description).Cascade(CascadeMode.Stop).NotEmpty().Length(3, QuizLimits.Description);
        RuleFor(command => command.CategoryIds).NotEmpty();
        RuleForEach(command => command.CategoryIds).NotEmpty();
        RuleFor(command => command.Settings!.TimeLimitSeconds).GreaterThan(0)
            .When(command => command.Settings is not null);
    }
}
