using Domain.Categories;
using Domain.Quizzes;
using Domain.Administration;
using Domain.Quizzes.Editor;
using Domain.Quizzes.Play;
using Domain.Quizzes.Live;
using Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Persistence;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<Account, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    internal DbSet<CleanupLease> CleanupLeases => Set<CleanupLease>();
    public DbSet<TechnicalStatistic> TechnicalStatistics => Set<TechnicalStatistic>();
    public DbSet<DailyStatistic> DailyStatistics => Set<DailyStatistic>();
    public DbSet<LiveRoom> LiveRooms => Set<LiveRoom>();
    internal DbSet<LiveAnswerBatch> LiveAnswerBatches => Set<LiveAnswerBatch>();
    public DbSet<LiveSeat> LiveSeats => Set<LiveSeat>();
    public DbSet<PlayRun> PlayRuns => Set<PlayRun>();
    public DbSet<ReservedCode> ReservedCodes => Set<ReservedCode>();
    public DbSet<Attempt> Attempts => Set<Attempt>();
    public DbSet<Participant> Participants => Set<Participant>();
    public DbSet<CatalogRetry> CatalogRetries => Set<CatalogRetry>();
    public DbSet<Poll> Polls => Set<Poll>();
    public DbSet<Participation> Participations => Set<Participation>();
    public DbSet<QuizWorkspace> QuizWorkspaces => Set<QuizWorkspace>();
    public DbSet<QuizBookmark> QuizBookmarks => Set<QuizBookmark>();
    public DbSet<QuizVersion> QuizVersions => Set<QuizVersion>();
    public DbSet<MediaAsset> MediaAssets => Set<MediaAsset>();
    public DbSet<MediaLink> MediaLinks => Set<MediaLink>();
    public DbSet<StorageUsage> StorageUsage => Set<StorageUsage>();
    public DbSet<AvatarItem> AvatarItems => Set<AvatarItem>();
    public DbSet<UserNotice> Notices => Set<UserNotice>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<PlatformSettings> PlatformSettings => Set<PlatformSettings>();
    public DbSet<CategoryProposal> CategoryProposals => Set<CategoryProposal>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
    public DbSet<EmailChallenge> EmailChallenges => Set<EmailChallenge>();
    public DbSet<AccountSession> Sessions => Set<AccountSession>();
    public DbSet<Quiz> Quizzes { get; init; }
    public DbSet<Category> Categories { get; init; }
    public DbSet<QuizCategory> QuizCategories { get; init; }
    public DbSet<QuizImage> QuizImages { get; init; }
    public DbSet<Question> Questions { get; init; }
    public DbSet<Answer> Answers { get; init; }
    
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasSequence<long>("finish_order");
        modelBuilder.Entity<LiveAnswerBatch>(entity =>
        {
            entity.HasKey(b => new { b.RunId, b.Part, b.Position });
            entity.Property(b => b.Part).HasDefaultValue(0);
            entity.HasOne<LiveRoom>().WithMany().HasForeignKey(b => b.RunId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<TechnicalStatistic>().HasIndex(s => s.Day);
        modelBuilder.Entity<CleanupLease>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.HasData(new CleanupLease { Id = 1 });
        });
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
    }
}
