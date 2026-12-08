namespace Api.Dtos.Quizzes;

public sealed record UpdateQuizDto(
    Guid Id,
    string Title,
    string Description,
    Guid[] CategoryIds,
    QuizSettingsDto? Settings = null);
