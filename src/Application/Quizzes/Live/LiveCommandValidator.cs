using Application.Quizzes.Play;
using FluentValidation;

namespace Application.Quizzes.Live;

public sealed class LiveCommandValidator : AbstractValidator<LiveCommand>
{
    public LiveCommandValidator()
    {
        When(x => x.Action == LiveAction.Answer, () =>
            RuleFor(x => x.Answer).NotNull().SetValidator(new AnswerInputValidator()!).OverridePropertyName("input"));
    }
}
