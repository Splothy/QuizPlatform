using System.ComponentModel.DataAnnotations;
using Application.Quizzes.Commands;

namespace Api.Dtos.Quizzes;

public sealed record CreateQuizDto(
    string Title,
    string Description,
    Guid[] CategoryIds,
    [Required] QuizSettingsDto Settings,
    CreateQuestionInput[]? Questions = null);
