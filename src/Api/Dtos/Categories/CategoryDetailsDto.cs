using Domain.Categories;

namespace Api.Dtos.Categories;

public sealed record CategoryDetailsDto(Guid Id, string Name, DateTime CreatedAt, IReadOnlyList<CategoryQuizDto> Quizzes)
{
    public static CategoryDetailsDto FromDomainModel(Category category) => new(
        category.Id.Value,
        category.Name,
        category.CreatedAt,
        category.QuizCategories
            .Select(link => new CategoryQuizDto(link.QuizId.Value, link.Quiz!.Title))
            .OrderBy(quiz => quiz.Title)
            .ToArray());
}

public sealed record CategoryQuizDto(Guid Id, string Title);
