using Domain.Quizzes.Editor;
using FluentValidation;

namespace Application.Quizzes.Commands;

public sealed class CreateQuizCommandValidator : AbstractValidator<CreateQuizCommand>
{
    public CreateQuizCommandValidator()
    {
        RuleFor(command => command.Title).Cascade(CascadeMode.Stop).NotEmpty().Length(3, QuizLimits.Title);
        RuleFor(command => command.Description).Cascade(CascadeMode.Stop).NotEmpty().Length(3, QuizLimits.Description);
        RuleFor(command => command.CategoryIds).NotEmpty();
        RuleForEach(command => command.CategoryIds).NotEmpty();
        RuleFor(command => command.Settings).NotNull();
        RuleFor(command => command.Settings.TimeLimitSeconds).GreaterThan(0)
            .When(command => command.Settings is not null);

        RuleFor(command => command.Questions).NotEmpty()
            .When(command => command.Questions is not null);
        RuleForEach(command => command.Questions).NotNull().ChildRules(question =>
        {
            question.RuleFor(item => item.Text).NotEmpty().MaximumLength(QuizLimits.Question);
            question.RuleFor(item => item.Answers).Cascade(CascadeMode.Stop)
                .Must(answers => answers is { Count: 4 })
                .WithMessage("Each question must have exactly four answers.")
                .Must(answers => answers.Count(answer => answer?.IsCorrect == true) == 1)
                .WithMessage("Each question must have exactly one correct answer.");
            question.RuleForEach(item => item.Answers).NotNull().ChildRules(answer =>
            {
                answer.RuleFor(item => item.Text).NotEmpty().MaximumLength(QuizLimits.Choice);
            });
        });
    }
}
