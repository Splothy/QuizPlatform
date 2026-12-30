using Domain.Quizzes;
using Domain.Quizzes.Editor;
using Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configurations;

public sealed class EditorConfiguration : IEntityTypeConfiguration<QuizWorkspace>,
    IEntityTypeConfiguration<QuizVersion>, IEntityTypeConfiguration<MediaAsset>,
    IEntityTypeConfiguration<MediaLink>, IEntityTypeConfiguration<StorageUsage>, IEntityTypeConfiguration<QuizBookmark>
{
    public void Configure(EntityTypeBuilder<QuizBookmark> builder)
    {
        builder.HasKey(b => new { b.AccountId, b.QuizId });
        builder.Property(b => b.QuizId).HasConversion(id => id.Value, value => new QuizId(value));
        builder.HasOne<Account>().WithMany().HasForeignKey(b => b.AccountId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Quiz>().WithMany().HasForeignKey(b => b.QuizId).OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<QuizWorkspace> builder)
    {
        builder.HasKey(w => w.QuizId);
        builder.Property(w => w.QuizId).HasConversion(id => id.Value, value => new QuizId(value));
        builder.HasOne<Quiz>().WithOne().HasForeignKey<QuizWorkspace>(w => w.QuizId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(w => w.SourceId).HasConversion(id => id!.Value, value => new QuizId(value));
        builder.HasIndex(w => w.SourceId);
        builder.HasIndex(w => w.PublishedId).IsUnique();
        builder.Property(w => w.Draft).HasColumnType("jsonb");
        builder.Property(w => w.QuestionTypes).HasColumnType("jsonb");
        builder.Property(w => w.Revision).IsConcurrencyToken();
    }

    public void Configure(EntityTypeBuilder<QuizVersion> builder)
    {
        builder.Property(v => v.QuizId).HasConversion(id => id.Value, value => new QuizId(value));
        builder.HasOne<Quiz>().WithMany().HasForeignKey(v => v.QuizId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(v => new { v.QuizId, v.PublishedAt });
        builder.Property(v => v.Payload).HasColumnType("jsonb");
        builder.HasIndex(v => v.PublishedAt).HasFilter("retained");
        builder.HasIndex(v => v.CategoryIds).HasMethod("gin");
    }

    public void Configure(EntityTypeBuilder<MediaAsset> builder)
    {
        builder.HasOne<Account>().WithMany().HasForeignKey(a => a.OwnerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(a => new { a.OwnerId, a.Hash }).IsUnique();
        builder.HasIndex(a => a.UnusedSince);
        builder.HasIndex(a => a.ObjectKey);
    }

    public void Configure(EntityTypeBuilder<MediaLink> builder)
    {
        builder.HasKey(l => new { l.QuizId, l.DocumentId, l.AssetId });
        builder.Property(l => l.QuizId).HasConversion(id => id.Value, value => new QuizId(value));
        builder.HasOne<Quiz>().WithMany().HasForeignKey(l => l.QuizId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<MediaAsset>().WithMany().HasForeignKey(l => l.AssetId).OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<StorageUsage> builder)
        => builder.Property(u => u.Id).ValueGeneratedNever();
}
