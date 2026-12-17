using Domain.Categories;
using Domain.Quizzes;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Persistence;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : DbContext(options)
{
    public DbSet<Quiz> Quizzes { get; init; }
    public DbSet<Category> Categories { get; init; }
    public DbSet<QuizCategory> QuizCategories { get; init; }
    public DbSet<QuizImage> QuizImages { get; init; }
    public DbSet<Question> Questions { get; init; }
    public DbSet<Answer> Answers { get; init; }
    
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(
            typeof(ApplicationDbContext).Assembly);

        base.OnModelCreating(modelBuilder);
    }
}
