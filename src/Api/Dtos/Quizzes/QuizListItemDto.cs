using Api.Dtos.Categories;
using Application.Common.Interfaces.Queries;

namespace Api.Dtos.Quizzes;

public sealed record QuizListItemDto(
    Guid Id,
    string Title,
    string Description,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    IReadOnlyList<CategoryDto> Categories,
    QuizSettingsDto Settings,
    int QuestionCount)
{
    public static QuizListItemDto FromDomainModel(QuizListItem item) => new(
        item.Quiz.Id.Value,
        item.Quiz.Title,
        item.Quiz.Description,
        item.Quiz.CreatedAt,
        item.Quiz.UpdatedAt,
        item.Quiz.QuizCategories.Select(link => CategoryDto.FromDomainModel(link.Category!)).ToArray(),
        QuizSettingsDto.FromDomainModel(item.Quiz.Settings),
        item.QuestionCount);
}
