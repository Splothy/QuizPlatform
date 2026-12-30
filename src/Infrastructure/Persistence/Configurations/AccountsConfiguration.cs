using Domain.Accounts;
using Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configurations;

public sealed class AccountsConfiguration : IEntityTypeConfiguration<Account>,
    IEntityTypeConfiguration<IdentityRole<Guid>>, IEntityTypeConfiguration<IdentityUserRole<Guid>>,
    IEntityTypeConfiguration<EmailChallenge>, IEntityTypeConfiguration<AccountSession>
{
    public static readonly Guid OwnerId = new("84e333a8-8abc-4701-a611-9a93ac925dd4");
    private static readonly Guid OwnerRole = new("bfb3e796-7288-4113-9851-160ff0000003");

    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.HasIndex(x => x.RegisteredAt).HasFilter("registered_at IS NOT NULL");
        builder.HasIndex(x => x.DeletedAt).HasFilter("deleted_at IS NOT NULL");
        builder.HasIndex(x => x.NormalizedEmail).IsUnique();
        builder.HasIndex(x => x.NormalizedNickname).IsUnique();
        builder.Property(x => x.ProfileType).HasConversion<string>();
    }

    public void Configure(EntityTypeBuilder<IdentityRole<Guid>> builder)
    {
        builder.HasData(
            Role(new Guid("bfb3e796-7288-4113-9851-160ff0000001"), AccountRoles.User),
            Role(new Guid("bfb3e796-7288-4113-9851-160ff0000002"), AccountRoles.Admin),
            Role(OwnerRole, AccountRoles.SuperAdmin));
    }

    private static IdentityRole<Guid> Role(Guid id, string name) =>
        new() { Id = id, Name = name, NormalizedName = name.ToUpperInvariant(), ConcurrencyStamp = id.ToString() };

    public void Configure(EntityTypeBuilder<IdentityUserRole<Guid>> builder)
    {
        builder.ToTable(t => t.HasCheckConstraint("ck_super_admin_owner",
            $"role_id <> '{OwnerRole}' OR user_id = '{OwnerId}'"));
    }

    public void Configure(EntityTypeBuilder<EmailChallenge> builder)
    {
        builder.HasIndex(x => new { x.NormalizedEmail, x.Purpose }).IsUnique();
        builder.HasIndex(x => x.ExpiresAt);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
    }

    public void Configure(EntityTypeBuilder<AccountSession> builder)
    {
        builder.HasIndex(x => x.ExpiresAt);
        builder.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);
    }
}
