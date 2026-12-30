namespace Domain.Quizzes;

using Domain.Categories;

public class Quiz
{
    public QuizId Id { get; private set; }
    public Guid OwnerId { get; private set; }
    public bool IsDraft { get; private set; } = true;
    public DateTime? DeletedAt { get; private set; }
    public bool DeletedWithOwner { get; private set; }
    public bool IsBlocked { get; private set; }
    public bool IsHidden { get; private set; }
    public DateTime? ReviewRequestedAt { get; private set; }
    public string Title { get; private set; }
    public string Description { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public QuizSettings Settings { get; private set; } = QuizSettings.Empty();
    public ICollection<QuizCategory> QuizCategories { get; private set; } = [];
    public ICollection<QuizImage> Images { get; private set; } = [];
    public ICollection<Question> Questions { get; private set; } = [];
    
    private Quiz(QuizId id, string title, string description, DateTime createdAt)
    {
        Id = id;
        Title = title;
        Description = description;
        CreatedAt = createdAt;
    }
    
    public static Quiz New(QuizId id, string title, string description, QuizSettings settings, Guid ownerId)
        => new(id, title, description, DateTime.UtcNow) { Settings = settings, OwnerId = ownerId };
    
    public void MoveToTrash(DateTime now)
    {
        DeletedAt = now;
        ReviewRequestedAt = null;
    }

    public void MarkPublished() => IsDraft = false;
    public void Restore() => DeletedAt = null;
    public void Block() => IsBlocked = true;
    public void Hide(bool hidden) => IsHidden = hidden;
    public void RequestReview(DateTime now) => ReviewRequestedAt = now;
    public void DecideReview(bool approved)
    {
        ReviewRequestedAt = null;
        IsBlocked = !approved;
    }

    public void AddCategory(CategoryId categoryId)
        => QuizCategories.Add(QuizCategory.New(Id, categoryId));

    public Question AddQuestion(string text)
    {
        var question = Question.New(QuestionId.New(), Id, text, Questions.Count);
        Questions.Add(question);
        return question;
    }

    public void SyncCategories(IEnumerable<CategoryId> categoryIds)
    {
        var requestedIds = categoryIds.ToHashSet();
        foreach (var link in QuizCategories.ToArray())
        {
            if (!requestedIds.Remove(link.CategoryId))
            {
                QuizCategories.Remove(link);
            }
        }

        foreach (var id in requestedIds)
        {
            AddCategory(id);
        }
    }

    public void UpdateDetails(string title, string description, QuizSettings settings)
    {
        Title = title;
        Description = description;
        Settings = settings;
        UpdatedAt = DateTime.UtcNow;
    }
}
