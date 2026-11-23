namespace Domain.Quizzes;

public class Quiz
{
    public QuizId Id { get; private set; }
    public string Title { get; private set; }
    public string Description { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public QuizSettings Settings { get; private set; }
    public ICollection<QuizCategory> QuizCategories { get; private set; } = [];
    public ICollection<QuizImage> Images { get; private set; } = [];
    
    private Quiz(QuizId id, string title, string description, DateTime createdAt, QuizSettings settings)
    {
        Id = id;
        Title = title;
        Description = description;
        CreatedAt = createdAt;
        Settings = settings;
    }
    
    public static Quiz New(QuizId id, string title, string description, QuizSettings settings)
        => new(id, title, description, DateTime.UtcNow, settings);
    
    public void UpdateDetails(string title, string description, QuizSettings settings)
    {
        Title = title;
        Description = description;
        Settings = settings;
        UpdatedAt = DateTime.UtcNow;
    }
}
