using Domain.Quizzes.Live;
using Domain.Quizzes.Play;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configurations;

public sealed class LiveConfiguration : IEntityTypeConfiguration<LiveRoom>, IEntityTypeConfiguration<LiveSeat>
{
    public void Configure(EntityTypeBuilder<LiveRoom> builder)
    {
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasOne<PlayRun>().WithOne().HasForeignKey<LiveRoom>(r => r.Id).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(r => r.HostId).IsUnique().HasFilter("ended_at IS NULL");
        builder.HasIndex(r => r.EndedAt).HasFilter("ended_at IS NOT NULL");
        builder.HasIndex(r => r.NextCheck).HasFilter("next_check IS NOT NULL");
        builder.Property(r => r.Layout).HasColumnType("jsonb");
    }

    public void Configure(EntityTypeBuilder<LiveSeat> builder)
    {
        builder.HasOne<LiveRoom>().WithMany().HasForeignKey(p => p.RunId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(p => new { p.RunId, p.PlayerId }).IsUnique();
        builder.HasIndex(p => p.PlayerId);
        builder.Property(p => p.History).HasColumnType("jsonb");
        builder.Property(p => p.Pending).HasColumnType("jsonb");
    }
}
