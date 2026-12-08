namespace Api.Dtos.Quizzes;

public sealed record CreateQuizDto(
    string Title,
    string Description,
    Guid[] CategoryIds,
    QuizSettingsDto? Settings = null);
