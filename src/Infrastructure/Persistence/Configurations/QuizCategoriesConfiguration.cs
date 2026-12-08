using Domain.Categories;
using Domain.Quizzes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configurations;

public class QuizCategoriesConfiguration : IEntityTypeConfiguration<QuizCategory>
{
    public void Configure(EntityTypeBuilder<QuizCategory> builder)
    {
        builder.HasKey(link => new { link.QuizId, link.CategoryId });

        builder.Property(link => link.QuizId)
            .HasConversion(id => id.Value, value => new QuizId(value));
        builder.Property(link => link.CategoryId)
            .HasConversion(id => id.Value, value => new CategoryId(value));

        builder.HasOne(link => link.Quiz)
            .WithMany(quiz => quiz.QuizCategories)
            .HasForeignKey(link => link.QuizId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(link => link.Category)
            .WithMany(category => category.QuizCategories)
            .HasForeignKey(link => link.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
