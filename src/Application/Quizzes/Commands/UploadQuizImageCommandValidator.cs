using FluentValidation;

namespace Application.Quizzes.Commands;

public sealed class UploadQuizImageCommandValidator: AbstractValidator<UploadQuizImageCommand>
{
    public UploadQuizImageCommandValidator()
    {
        RuleFor(command => command.QuizId).NotEmpty();
        RuleFor(command => command.OriginalName).Cascade(CascadeMode.Stop).NotEmpty()
            .Must(QuizImageFilePath.HasSafeExtension).WithMessage("The file extension must be alphanumeric.");
        RuleFor(command => command.Length).GreaterThan(0);
        RuleFor(command => command.Content).NotNull();

    }
}
