using FluentValidation;

namespace Api.Dtos.Categories;

public sealed record CreateCategoryDto(string Name);

public sealed class CreateCategoryDtoValidator : AbstractValidator<CreateCategoryDto>
{
    public CreateCategoryDtoValidator()
    {
        RuleFor(request => request.Name).NotEmpty();
    }
}
