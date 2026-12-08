using Domain.Quizzes;

namespace Api.Dtos.Quizzes;

public sealed record QuizSettingsDto(
    int? TimeLimitSeconds,
    bool? ShuffleQuestions,
    bool? ShowCorrectAnswers)
{
    public QuizSettings ToDomainModel()
        => QuizSettings.New(TimeLimitSeconds, ShuffleQuestions, ShowCorrectAnswers);

    public static QuizSettingsDto FromDomainModel(QuizSettings settings)
        => new(settings.TimeLimitSeconds, settings.ShuffleQuestions, settings.ShowCorrectAnswers);
}
