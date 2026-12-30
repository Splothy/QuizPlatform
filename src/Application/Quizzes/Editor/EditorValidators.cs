using Domain.Quizzes.Editor;
using FluentValidation;

namespace Application.Quizzes.Editor;

public sealed class SaveDraftValidator : AbstractValidator<SaveDraft>
{
    public SaveDraftValidator()
    {
        RuleFor(x => x.Document).Cascade(CascadeMode.Stop).NotNull().Custom((document, context) =>
        {
            if (PublicationRules.CheckShape(document.Normalize()) is { } error)
                context.AddFailure(error);
        });
    }
}

public sealed class PublishDraftValidator : AbstractValidator<PublishDraft>
{
    public PublishDraftValidator()
    {
        RuleFor(x => x.Visibility).Must(value => value is "public" or "private" or "unlisted")
            .WithMessage("Select a valid visibility.");
        RuleFor(x => x.ConfirmPublic).Equal(true).When(x => x.Visibility == "public")
            .WithMessage("Explicitly confirm public access.");
    }
}

public sealed class DuplicateQuizValidator : AbstractValidator<DuplicateQuiz>
{
    public DuplicateQuizValidator()
    {
        RuleFor(x => x.QuestionIds).Must(ids => ids is { Length: > 0 } && ids.Distinct().Count() == ids.Length)
            .WithMessage("Select distinct questions.");
    }
}
