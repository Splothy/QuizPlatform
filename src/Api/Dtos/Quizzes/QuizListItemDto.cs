using Api.Dtos.Categories;
using Domain.Quizzes;

namespace Api.Dtos.Quizzes;

public sealed record QuizListItemDto(
    Guid Id,
    string Title,
    string Description,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    IReadOnlyList<CategoryDto> Categories,
    QuizSettingsDto Settings)
{
    public static QuizListItemDto FromDomainModel(Quiz quiz) => new(
        quiz.Id.Value,
        quiz.Title,
        quiz.Description,
        quiz.CreatedAt,
        quiz.UpdatedAt,
        quiz.QuizCategories.Select(link => CategoryDto.FromDomainModel(link.Category!)).ToArray(),
        QuizSettingsDto.FromDomainModel(quiz.Settings));
}
