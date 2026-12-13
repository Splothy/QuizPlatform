using System.ComponentModel.DataAnnotations;

namespace Api.Dtos.Quizzes;

public sealed record CreateQuizDto(
    string Title,
    string Description,
    Guid[] CategoryIds,
    [Required] QuizSettingsDto Settings);
