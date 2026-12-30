using System.Text.Json;
using Domain.Quizzes;
using Domain.Quizzes.Editor;
using Domain.Quizzes.Play;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configurations;

public sealed class PlayConfiguration : IEntityTypeConfiguration<PlayRun>, IEntityTypeConfiguration<ReservedCode>,
    IEntityTypeConfiguration<Participant>, IEntityTypeConfiguration<Attempt>, IEntityTypeConfiguration<Poll>,
    IEntityTypeConfiguration<Participation>, IEntityTypeConfiguration<DailyStatistic>,
    IEntityTypeConfiguration<CatalogRetry>
{
    private static void QuizLink<T>(EntityTypeBuilder<T> builder) where T : class
    {
        builder.Property<QuizId>("QuizId").HasConversion(id => id.Value, id => new QuizId(id));
        builder.HasOne<Quiz>().WithMany().HasForeignKey("QuizId").OnDelete(DeleteBehavior.Cascade);
    }

    private static void Rules(PropertyBuilder<PlayRules> property) => property.HasColumnType("jsonb")
        .HasConversion(r => JsonSerializer.Serialize(r, JsonSerializerOptions.Default),
            json => JsonSerializer.Deserialize<PlayRules>(json, JsonSerializerOptions.Default)!);

    public void Configure(EntityTypeBuilder<DailyStatistic> b)
    {
        QuizLink(b);
        b.HasKey(s => new { s.Day, s.QuizId });
    }

    public void Configure(EntityTypeBuilder<PlayRun> b)
    {
        QuizLink(b);
        b.HasOne<QuizVersion>().WithMany().HasForeignKey(r => r.VersionId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(r => r.Key).IsUnique();
        b.HasIndex(r => r.Code);
        b.HasIndex(r => r.LiveStartedAt).HasFilter("live_started_at IS NOT NULL");
        b.HasIndex(r => r.ClosesAt);
        b.HasIndex(r => r.DetailsUntil).HasFilter("live AND details_until IS NOT NULL");
        Rules(b.Property(r => r.Rules));
    }

    public void Configure(EntityTypeBuilder<ReservedCode> b)
    {
        b.HasKey(c => c.Code);
        b.HasIndex(c => c.ReleaseAt);
    }

    public void Configure(EntityTypeBuilder<Poll> b) => QuizLink(b);

    public void Configure(EntityTypeBuilder<Participation> b)
    {
        b.HasKey(p => new { p.PollId, p.PlayerId });
        b.HasOne<Poll>().WithMany().HasForeignKey(p => p.PollId).OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<Participant> b)
    {
        QuizLink(b);
        b.HasIndex(p => new { p.Scope, p.PlayerId, p.Variant }).IsUnique();
        b.HasIndex(p => p.LateAttemptId).IsUnique().HasFilter("late_attempt_id IS NOT NULL");
        b.HasIndex(p => new { p.QuizId, p.LastCompletion });
        b.HasIndex(p => p.PlayerId);
        b.Property(p => p.ActiveDays).HasDefaultValueSql("'{}'::date[]");
        b.HasIndex(p => p.ActiveDays).HasMethod("gin");
    }

    public void Configure(EntityTypeBuilder<CatalogRetry> b)
    {
        b.HasKey(r => r.FinishOrder);
        b.Property(r => r.FinishOrder).ValueGeneratedNever();
        b.HasOne<Participant>().WithMany().HasForeignKey(r => r.ParticipantId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(r => r.FinishedAt);
    }

    public void Configure(EntityTypeBuilder<Attempt> b)
    {
        b.HasOne<PlayRun>().WithMany().HasForeignKey(a => a.RunId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Participant>().WithMany().HasForeignKey(a => a.ParticipantId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(a => new { a.Scope, a.PlayerId }).IsUnique().HasFilter("finished_at IS NULL");
        b.HasIndex(a => new { a.Scope, a.PlayerId, a.RequestId }).IsUnique();
        b.HasIndex(a => new { a.StartedAt, a.Id }).HasFilter("NOT summarized");
        b.HasIndex(a => new { a.ExpiresAt, a.Id })
            .HasFilter("NOT summarized AND finished_at IS NOT NULL AND expires_at IS NOT NULL");
        b.HasIndex(a => a.NextCheck).HasFilter("next_check IS NOT NULL");
        b.HasIndex(a => a.ExpiresAt).HasFilter("expires_at IS NOT NULL");
        b.Property(a => a.State).HasColumnType("jsonb");
        Rules(b.Property(a => a.Rules));
    }
}
