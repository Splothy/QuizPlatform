using Domain.Quizzes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configurations;

public class QuizImagesConfiguration : IEntityTypeConfiguration<QuizImage>
{
    public void Configure(EntityTypeBuilder<QuizImage> builder)
    {
        builder.HasKey(image => image.Id);
        builder.Property(image => image.Id)
            .HasConversion(id => id.Value, value => new QuizImageId(value));

        builder.Property(image => image.OriginalName).IsRequired();
        builder.Property(image => image.QuizId)
            .HasConversion(id => id.Value, value => new QuizId(value));

        builder.HasOne(image => image.Quiz)
            .WithMany(quiz => quiz.Images)
            .HasForeignKey(image => image.QuizId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);
    }
}
