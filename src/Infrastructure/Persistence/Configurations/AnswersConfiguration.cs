using Domain.Quizzes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configurations;

public class AnswersConfiguration : IEntityTypeConfiguration<Answer>
{
    public void Configure(EntityTypeBuilder<Answer> builder)
    {
        builder.HasKey(answer => answer.Id);
        builder.Property(answer => answer.Id)
            .HasConversion(id => id.Value, value => new AnswerId(value));
        builder.Property(answer => answer.QuestionId)
            .HasConversion(id => id.Value, value => new QuestionId(value));
        builder.Property(answer => answer.Text).IsRequired();
        builder.HasIndex(answer => new { answer.QuestionId, answer.Position }).IsUnique();

        builder.HasOne(answer => answer.Question)
            .WithMany(question => question.Answers)
            .HasForeignKey(answer => answer.QuestionId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);
    }
}
