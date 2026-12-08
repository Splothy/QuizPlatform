using Domain.Quizzes;

namespace Api.Dtos.Quizzes;

public sealed record QuizDto(
    Guid Id,
    string Title,
    string Description,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    IReadOnlyList<Guid> CategoryIds,
    QuizSettingsDto Settings)
{
    public static QuizDto FromDomainModel(Quiz quiz) => new(
        quiz.Id.Value,
        quiz.Title,
        quiz.Description,
        quiz.CreatedAt,
        quiz.UpdatedAt,
        quiz.QuizCategories.Select(link => link.CategoryId.Value).ToArray(),
        QuizSettingsDto.FromDomainModel(quiz.Settings));
}
