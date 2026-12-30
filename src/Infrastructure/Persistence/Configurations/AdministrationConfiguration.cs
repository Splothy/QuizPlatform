using Domain.Administration;
using Domain.Quizzes;
using Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configurations;

public sealed class AdministrationConfiguration : IEntityTypeConfiguration<PlatformSettings>,
    IEntityTypeConfiguration<AvatarItem>, IEntityTypeConfiguration<Report>, IEntityTypeConfiguration<UserNotice>,
    IEntityTypeConfiguration<CategoryProposal>, IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<PlatformSettings> builder)
    {
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.ToTable(t => t.HasCheckConstraint("ck_single_settings", "id = 1"));
        builder.HasData(new PlatformSettings());
    }

    public void Configure(EntityTypeBuilder<CategoryProposal> builder)
    {
        builder.Property(p => p.Status).HasConversion<string>();
        builder.HasOne<Account>().WithMany().HasForeignKey(p => p.AuthorId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(p => new { p.AuthorId, p.NormalizedName }).IsUnique().HasFilter("status = 'Pending'");
        builder.HasIndex(p => new { p.Status, p.CreatedAt });
    }

    public void Configure(EntityTypeBuilder<AvatarItem> builder)
    {
        builder.HasIndex(a => a.AssetKey).IsUnique();
        builder.HasData(
            new AvatarItem { Id = new Guid("64eae525-d811-4454-9c39-f3e6d3500b00"),
                Name = "Гравець", Kind = "character", AssetKey = "player" },
            new AvatarItem { Id = new Guid("64eae525-d811-4454-9c39-f3e6d3500b01"),
                Name = "Кепка", Kind = "clothing", AssetKey = "cap" });
    }

    public void Configure(EntityTypeBuilder<Report> builder)
    {
        builder.ToTable(t => t.HasCheckConstraint("ck_report_target",
            "(quiz_id IS NULL) <> (user_id IS NULL)"));
        builder.HasOne<Account>().WithMany().HasForeignKey(r => r.AuthorId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Account>().WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(r => r.QuizId).HasConversion(id => id!.Value, value => new QuizId(value));
        builder.HasOne<Quiz>().WithMany().HasForeignKey(r => r.QuizId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(r => new { r.QuizId, r.AuthorId }).IsUnique().HasFilter("closed_at IS NULL");
        builder.HasIndex(r => new { r.UserId, r.AuthorId }).IsUnique().HasFilter("closed_at IS NULL");
        builder.HasIndex(r => new { r.ClosedAt, r.CreatedAt });
    }

    public void Configure(EntityTypeBuilder<UserNotice> builder)
    {
        builder.Property(n => n.QuizId).HasConversion(id => id!.Value, value => new QuizId(value));
        builder.HasOne<Quiz>().WithMany().HasForeignKey(n => n.QuizId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<Account>().WithMany().HasForeignKey(n => n.AccountId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(n => new { n.AccountId, n.CreatedAt });
        builder.HasIndex(n => n.ExpiresAt);
    }

    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.HasIndex(e => new { e.ActorId, e.CreatedAt });
        builder.HasIndex(e => e.TargetId);
        builder.HasIndex(e => e.CreatedAt);
    }
}
