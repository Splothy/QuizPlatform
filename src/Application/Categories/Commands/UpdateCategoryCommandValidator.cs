using FluentValidation;

namespace Application.Categories.Commands;

public sealed class UpdateCategoryCommandValidator : AbstractValidator<UpdateCategoryCommand>
{
    public UpdateCategoryCommandValidator()
    {
        RuleFor(command => command.Id).NotEmpty();
        RuleFor(command => command.Name).Cascade(CascadeMode.Stop).NotEmpty().MaximumLength(255);
    }
}
