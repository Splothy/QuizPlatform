using Domain.Quizzes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configurations;

public class QuestionsConfiguration : IEntityTypeConfiguration<Question>
{
    public void Configure(EntityTypeBuilder<Question> builder)
    {
        builder.HasKey(question => question.Id);
        builder.Property(question => question.Id)
            .HasConversion(id => id.Value, value => new QuestionId(value));
        builder.Property(question => question.QuizId)
            .HasConversion(id => id.Value, value => new QuizId(value));
        builder.Property(question => question.Text).IsRequired();
        builder.HasIndex(question => new { question.QuizId, question.Position }).IsUnique();

        builder.HasOne(question => question.Quiz)
            .WithMany(quiz => quiz.Questions)
            .HasForeignKey(question => question.QuizId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);
    }
}
