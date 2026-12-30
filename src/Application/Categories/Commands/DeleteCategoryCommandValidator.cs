using FluentValidation;

namespace Application.Categories.Commands;

public sealed class DeleteCategoryCommandValidator : AbstractValidator<DeleteCategoryCommand>
{
    public DeleteCategoryCommandValidator()
    {
        RuleFor(command => command.Id).NotEmpty();
        RuleFor(command => command.ReplacementId).Must((request, id) => id != Guid.Empty && id != request.Id)
            .WithMessage("Choose a different replacement category.");
    }
}
