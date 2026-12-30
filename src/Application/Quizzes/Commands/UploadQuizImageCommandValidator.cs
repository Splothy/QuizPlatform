using FluentValidation;

namespace Application.Quizzes.Commands;

public sealed class UploadQuizImageCommandValidator: AbstractValidator<UploadQuizImageCommand>
{
    public UploadQuizImageCommandValidator()
    {
        RuleFor(command => command.QuizId).NotEmpty();
        RuleFor(command => command.OriginalName).Cascade(CascadeMode.Stop).NotEmpty()
            .Must(QuizImageFilePath.HasSafeExtension).WithMessage("The file extension must be alphanumeric.");
        RuleFor(command => command.Length).InclusiveBetween(1L, (long)Domain.Quizzes.Editor.QuizLimits.UploadBytes);
        RuleFor(command => command.Content).NotNull();

    }
}
