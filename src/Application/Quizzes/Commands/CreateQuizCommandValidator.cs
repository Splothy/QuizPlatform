using FluentValidation;

namespace Application.Quizzes.Commands;

public sealed class CreateQuizCommandValidator : AbstractValidator<CreateQuizCommand>
{
    public CreateQuizCommandValidator()
    {
        RuleFor(command => command.Title).Cascade(CascadeMode.Stop).NotEmpty().Length(3, 255);
        RuleFor(command => command.Description).Cascade(CascadeMode.Stop).NotEmpty().Length(3, 500);
        RuleFor(command => command.CategoryIds).NotEmpty();
        RuleForEach(command => command.CategoryIds).NotEmpty();
        RuleFor(command => command.Settings).NotNull();
        RuleFor(command => command.Settings.TimeLimitSeconds).GreaterThan(0)
            .When(command => command.Settings is not null);
    }
}
