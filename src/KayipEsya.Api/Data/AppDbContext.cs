using KayipEsya.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    // PostgreSQL context may inherit this shared model without changing SQLite migrations.
    protected AppDbContext(DbContextOptions options) : base(options) { }

    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<AdminAuditLog> AdminAuditLogs => Set<AdminAuditLog>();
    public DbSet<ModerationCase> ModerationCases => Set<ModerationCase>();
    public DbSet<ReportVisibilityAudit> ReportVisibilityAudits => Set<ReportVisibilityAudit>();
    public DbSet<ItemReport> Reports => Set<ItemReport>();
    public DbSet<OwnershipClaim> OwnershipClaims
    => Set<OwnershipClaim>();
    public DbSet<ClaimMessage> ClaimMessages => Set<ClaimMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppUser>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(254).IsRequired();
            e.Property(x => x.DisplayName).HasMaxLength(80).IsRequired();
            e.Property(x => x.PasswordHash).HasMaxLength(500).IsRequired();
            e.Property(x => x.Role).HasConversion<int>().HasDefaultValue(UserRole.User);
        });

        modelBuilder.Entity<AdminAuditLog>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Action).HasMaxLength(60).IsRequired();
            e.Property(x => x.OldRole).HasConversion<int>();
            e.Property(x => x.NewRole).HasConversion<int>();
            e.HasIndex(x => new { x.TargetUserId, x.OccurredAtUtc });
            e.HasIndex(x => new { x.ActorId, x.OccurredAtUtc });
        });

        modelBuilder.Entity<ModerationCase>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.TargetType).HasConversion<int>();
            e.Property(x => x.Reason).HasConversion<int>();
            e.Property(x => x.Status).HasConversion<int>();
            e.Property(x => x.Note).HasMaxLength(500).IsRequired();
            e.Property(x => x.ReviewNote).HasMaxLength(500);
            e.HasIndex(x => new { x.ReporterId, x.TargetType, x.TargetId }).IsUnique();
            e.HasIndex(x => new { x.Status, x.CreatedAtUtc });
        });

        modelBuilder.Entity<ReportVisibilityAudit>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            e.HasIndex(x => new { x.ReportId, x.OccurredAtUtc });
            e.HasIndex(x => new { x.ActorId, x.OccurredAtUtc });
        });

        modelBuilder.Entity<ItemReport>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.ReportType, x.Status, x.Category });
            e.Property(x => x.Category).HasMaxLength(60).IsRequired();
            e.Property(x => x.IsHidden).HasDefaultValue(false);
            e.Property(x => x.Title).HasMaxLength(120).IsRequired();
            e.Property(x => x.Description).HasMaxLength(2000).IsRequired();
            e.Property(x => x.Color).HasMaxLength(40);
            e.Property(x => x.Brand).HasMaxLength(60);
            e.Property(x => x.LocationText).HasMaxLength(140).IsRequired();
            e.HasOne(x => x.Owner)
                .WithMany(x => x.Reports)
                .HasForeignKey(x => x.OwnerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ClaimMessage>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Body).HasMaxLength(500).IsRequired();
            e.HasIndex(x => new { x.OwnershipClaimId, x.CreatedAtUtc });
            e.HasOne(x => x.OwnershipClaim).WithMany()
                .HasForeignKey(x => x.OwnershipClaimId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Sender).WithMany()
                .HasForeignKey(x => x.SenderId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OwnershipClaim>(e =>
        {
            e.HasKey(x => x.Id);

            e.HasIndex(x => new
            {
                x.LostReportId,
                x.FoundReportId
            }).IsUnique();

            e.HasIndex(x => new
            {
                x.RequesterId,
                x.Status
            });

            e.Property(x => x.Status)
                .HasConversion<int>();

            e.HasOne(x => x.LostReport)
                .WithMany()
                .HasForeignKey(x => x.LostReportId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(x => x.FoundReport)
                .WithMany()
                .HasForeignKey(x => x.FoundReportId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(x => x.Requester)
                .WithMany()
                .HasForeignKey(x => x.RequesterId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne(x => x.Reviewer)
                .WithMany()
                .HasForeignKey(x => x.ReviewerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

    }
}
