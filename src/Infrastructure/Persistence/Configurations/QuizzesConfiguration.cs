using Domain.Quizzes;
using Infrastructure.Persistence.Converters;
using Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configurations;

public class QuizzesConfiguration : IEntityTypeConfiguration<Quiz>
{
    public void Configure(EntityTypeBuilder<Quiz> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasConversion(id => id.Value, value => new QuizId(value));

        builder.Property(x => x.Title).HasMaxLength(255).IsRequired();
        builder.HasOne<Account>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(x => x.DeletedAt).HasFilter("deleted_at IS NOT NULL");
        builder.HasIndex(x => new { x.OwnerId, x.Title }).IsUnique();
        builder.Property(x => x.Description).HasMaxLength(500).IsRequired();

        builder.Property(x => x.CreatedAt).HasConversion(new DateTimeUtcConverter());
        builder.Property(x => x.UpdatedAt).HasConversion(new DateTimeUtcConverter());

        builder.OwnsOne(x => x.Settings, settings => settings.ToJson("settings"));
        builder.Navigation(x => x.Settings).IsRequired();
    }
}
