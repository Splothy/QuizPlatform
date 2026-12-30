using Domain.Quizzes.Editor;
using FluentValidation;

namespace Application.Quizzes.Play;

public sealed class StartAttemptValidator : AbstractValidator<StartAttempt>
{
    public StartAttemptValidator()
    {
        RuleFor(x => x.Input.RequestId).NotEmpty().OverridePropertyName("requestId");
        RuleFor(x => x.Input.TabId).NotEmpty().OverridePropertyName("tabId");
        RuleFor(x => x.Input.Name).MaximumLength(QuizLimits.PlayerName).OverridePropertyName("name");
    }
}

internal sealed class AnswerInputValidator : AbstractValidator<AnswerInput>
{
    public AnswerInputValidator()
    {
        RuleFor(x => x.RequestId).NotEmpty();
        RuleFor(x => x.QuestionId).NotEmpty();
        RuleFor(x => x.Answer).NotNull().SetValidator(new ResponseInputValidator()).OverridePropertyName("answer");
    }
}

internal sealed class ResponseInputValidator : AbstractValidator<ResponseInput>
{
    public ResponseInputValidator()
    {
        RuleFor(x => x.Text).MaximumLength(QuizLimits.TextAnswer).OverridePropertyName("text");
        RuleForEach(x => x.Matches).Must(pair => pair.Value is { Length: <= QuizLimits.Choice })
            .WithMessage($"Максимальна довжина відповідності — {QuizLimits.Choice} символів.")
            .OverridePropertyName("matches");
    }
}

public sealed class PlayActionValidator : AbstractValidator<PlayAction>
{
    public PlayActionValidator()
    {
        When(x => x.Kind == ActionKind.Answer, () =>
            RuleFor(x => x.Answer).NotNull().SetValidator(new AnswerInputValidator()!).OverridePropertyName(""));
    }
}
