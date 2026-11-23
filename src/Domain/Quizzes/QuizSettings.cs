namespace Domain.Quizzes;

public class QuizSettings
{
    public int? TimeLimitSeconds { get; private set; }
    public bool? ShuffleQuestions { get; private set; }
    public bool? ShowCorrectAnswers { get; private set; }

    private QuizSettings(int? timeLimitSeconds, bool? shuffleQuestions, bool? showCorrectAnswers)
    {
        TimeLimitSeconds = timeLimitSeconds;
        ShuffleQuestions = shuffleQuestions;
        ShowCorrectAnswers = showCorrectAnswers;
    }
    
    public static QuizSettings New(
        int? timeLimitSeconds,
        bool? shuffleQuestions,
        bool? showCorrectAnswers)
        => new(timeLimitSeconds, shuffleQuestions, showCorrectAnswers);

    public static QuizSettings Empty() => new(null, null, null);
}