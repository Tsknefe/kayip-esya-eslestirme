using KayipEsya.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    // PostgreSQL context may inherit this shared model without changing SQLite migrations.
    protected AppDbContext(DbContextOptions options) : base(options) { }

    public DbSet<AppUser> Users => Set<AppUser>();

    public DbSet<StudentApplication> StudentApplications
        => Set<StudentApplication>();

    public DbSet<RegistrationLegalAcceptance> RegistrationLegalAcceptances
        => Set<RegistrationLegalAcceptance>();
    public DbSet<PrivacyConsentEvent> PrivacyConsentEvents => Set<PrivacyConsentEvent>();
    public DbSet<PrivacyPhotoRevocation> PrivacyPhotoRevocations => Set<PrivacyPhotoRevocation>();
    public DbSet<PrivacyPhotoPublication> PrivacyPhotoPublications => Set<PrivacyPhotoPublication>();
    public DbSet<AdminAuditLog> AdminAuditLogs => Set<AdminAuditLog>();
    public DbSet<PickupLocationAuditLog> PickupLocationAuditLogs
        => Set<PickupLocationAuditLog>();
    public DbSet<ModerationCase> ModerationCases => Set<ModerationCase>();
    public DbSet<ReportVisibilityAudit> ReportVisibilityAudits => Set<ReportVisibilityAudit>();
    public DbSet<ItemReport> Reports => Set<ItemReport>();
    public const string UniqueWinningClaimIndex = "UX_OwnershipClaims_FoundReportId_Winning";

    public DbSet<OwnershipClaim> OwnershipClaims
    => Set<OwnershipClaim>();

    public DbSet<ClaimMessage> ClaimMessages => Set<ClaimMessage>();
    public DbSet<ClaimHandoverToken> ClaimHandoverTokens => Set<ClaimHandoverToken>();
    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();
    public DbSet<PickupLocation> PickupLocations => Set<PickupLocation>();
    public DbSet<PickupLocationStaff> PickupLocationStaff => Set<PickupLocationStaff>();
    public DbSet<PickupConversation> PickupConversations => Set<PickupConversation>();
    public DbSet<PickupConversationMessage> PickupConversationMessages => Set<PickupConversationMessage>();
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StudentApplication>(e =>
        {
            e.ToTable("StudentApplications");
            e.HasKey(x => x.Id);

            e.Property(x => x.StudentNumber)
                .HasMaxLength(32).IsRequired();

            e.Property(x => x.Email)
                .HasMaxLength(254).IsRequired();

            e.Property(x => x.DisplayName)
                .HasMaxLength(80).IsRequired();

            e.Property(x => x.PasswordHash)
                .HasMaxLength(500);

            e.Property(x => x.Status)
                .HasConversion<int>()
                .IsConcurrencyToken();

            e.Property(x => x.PrivacyNoticeVersion)
                .HasMaxLength(64).IsRequired();

            e.Property(x => x.PrivacyNoticeSha256)
                .HasMaxLength(64).IsRequired();

            e.Property(x => x.TermsVersion)
                .HasMaxLength(64).IsRequired();

            e.Property(x => x.TermsSha256)
                .HasMaxLength(64).IsRequired();

            e.Property(x => x.DecisionReasonCode)
                .HasMaxLength(64);

            e.HasIndex(x => x.StudentNumber)
                .IsUnique()
                .HasFilter("\"Status\" = 0");

            e.HasIndex(x => x.Email)
                .IsUnique()
                .HasFilter("\"Status\" = 0");

            e.HasIndex(x => new
            {
                x.Status,
                x.CreatedAtUtc
            });

            e.HasIndex(x => x.ApprovedUserId)
                .IsUnique();
        });

        modelBuilder.Entity<RegistrationLegalAcceptance>(e =>
        {
            e.ToTable("RegistrationLegalAcceptances");
            e.HasKey(x => x.Id);

            e.Property(x => x.PrivacyNoticeVersion)
                .HasMaxLength(64).IsRequired();

            e.Property(x => x.PrivacyNoticeSha256)
                .HasMaxLength(64).IsRequired();

            e.Property(x => x.TermsVersion)
                .HasMaxLength(64).IsRequired();

            e.Property(x => x.TermsSha256)
                .HasMaxLength(64).IsRequired();

            e.HasIndex(x => new
            {
                x.UserId,
                x.PrivacyNoticeVersion,
                x.TermsVersion
            }).IsUnique();

            e.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PrivacyPhotoPublication>(e =>
        {
            e.ToTable("PrivacyPhotoPublications", t =>
            {
                t.HasCheckConstraint(
                    "CK_PrivacyPhotoPublications_State",
                    "\"State\" IN (0, 1, 2)");

                t.HasCheckConstraint(
                    "CK_PrivacyPhotoPublications_Purpose",
                    "\"Purpose\" = 2");

                t.HasCheckConstraint(
                    "CK_PrivacyPhotoPublications_Revision",
                    "\"GrantRevision\" >= 1");

                t.HasCheckConstraint(
                    "CK_PrivacyPhotoPublications_DocumentHash",
                    "length(\"DocumentSha256\") = 64");

                t.HasCheckConstraint(
                    "CK_PrivacyPhotoPublications_ArtifactHash",
                    "length(\"ArtifactSha256\") = 64");

                t.HasCheckConstraint(
                    "CK_PrivacyPhotoPublications_Controller",
                    "length(\"ControllerProfile\") BETWEEN 1 AND 64");

                t.HasCheckConstraint(
                    "CK_PrivacyPhotoPublications_DocumentVersion",
                    "length(\"DocumentVersion\") BETWEEN 1 AND 64");

                t.HasCheckConstraint(
                    "CK_PrivacyPhotoPublications_Revocation",
                    "((\"State\" IN (0, 1) AND \"RevokedAtUtc\" IS NULL) OR " +
                    "(\"State\" = 2 AND \"RevokedAtUtc\" IS NOT NULL AND " +
                    "\"RevokedAtUtc\" >= \"StagedAtUtc\"))");
            });

            e.HasKey(x => x.GenerationId);
            e.Property(x => x.GenerationId).ValueGeneratedNever();

            e.Property(x => x.State)
                .HasConversion<int>()
                .IsConcurrencyToken();

            e.Property(x => x.Purpose).HasConversion<int>();

            e.Property(x => x.ControllerProfile)
                .HasMaxLength(64).IsRequired();

            e.Property(x => x.DocumentVersion)
                .HasMaxLength(64).IsRequired();

            e.Property(x => x.DocumentSha256)
                .HasMaxLength(64).IsRequired();

            e.Property(x => x.ArtifactSha256)
                .HasMaxLength(64).IsRequired();

            e.HasIndex(x => x.ReportId);

            e.HasIndex(x => x.ReportId,
                    "UX_PrivacyPhotoPublications_CurrentReport")
                .IsUnique()
                .HasDatabaseName("UX_PrivacyPhotoPublications_CurrentReport")
                .HasFilter("\"State\" IN (0, 1)");

            e.HasIndex(x => new { x.OwnerId, x.Purpose, x.State });

            e.HasOne<ItemReport>()
                .WithMany()
                .HasForeignKey(x => x.ReportId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(x => x.OwnerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PrivacyPhotoRevocation>(e =>
        {
            e.ToTable("PrivacyPhotoRevocations", t =>
            {
                t.HasCheckConstraint("CK_PrivacyPhotoRevocations_Completion",
                    "\"CleanupCompletedAtUtc\" IS NULL OR \"CleanupCompletedAtUtc\" >= \"RevokedAtUtc\"");
            });
            e.HasKey(x => new { x.ReportId, x.GenerationId });
            e.Property(x => x.ReportId).ValueGeneratedNever();
            e.Property(x => x.GenerationId).ValueGeneratedNever();
            e.HasIndex(x => new { x.CleanupCompletedAtUtc, x.RevokedAtUtc });
            // Keep the tombstone until an explicit, approved retention workflow.
            // Report removal must not accidentally lose a pending cleanup record.
            e.HasOne<ItemReport>().WithMany().HasForeignKey(x => x.ReportId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PrivacyConsentEvent>(e =>
        {
            e.ToTable("PrivacyConsentEvents", t =>
            {
                t.HasCheckConstraint("CK_PrivacyConsentEvents_Purpose", "\"Purpose\" IN (1, 2, 3)");
                t.HasCheckConstraint("CK_PrivacyConsentEvents_Action", "\"Action\" IN (1, 2)");
                t.HasCheckConstraint("CK_PrivacyConsentEvents_Revision", "\"Revision\" >= 1");
                t.HasCheckConstraint("CK_PrivacyConsentEvents_DocumentVersion", "length(\"DocumentVersion\") BETWEEN 1 AND 64");
                t.HasCheckConstraint("CK_PrivacyConsentEvents_DocumentSha256", "length(\"DocumentSha256\") = 64");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.DocumentVersion).HasMaxLength(64).IsRequired();
            e.Property(x => x.DocumentSha256).HasMaxLength(64).IsRequired();
            e.HasIndex(x => new { x.UserId, x.Purpose, x.Revision }).IsUnique();
            // Prevent implicit evidence loss. Explicit retention/deletion policy is a later step.
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AppUser>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Email).IsUnique();
            e.HasIndex(x => x.StudentNumber).IsUnique();
            e.Property(x => x.StudentNumber).HasMaxLength(32);
            e.Property(x => x.Email).HasMaxLength(254).IsRequired();
            e.Property(x => x.DisplayName).HasMaxLength(80).IsRequired();
            e.Property(x => x.PasswordHash).HasMaxLength(500).IsRequired();
            e.Property(x => x.Role).HasConversion<int>().HasDefaultValue(UserRole.User);
        });

        // Audit history keeps identifiers, not cascade-deleted relations.
        modelBuilder.Entity<PickupLocationAuditLog>(e =>
        {
            e.ToTable("PickupLocationAuditLogs");
            e.HasKey(x => x.Id);

            e.Property(x => x.Action)
                .HasConversion<int>()
                .IsRequired();

            e.Property(x => x.OccurredAtUtc)
                .IsRequired();

            e.HasIndex(x => new
            {
                x.PickupLocationId,
                x.OccurredAtUtc
            });

            e.HasIndex(x => new
            {
                x.ActorId,
                x.OccurredAtUtc
            });

            e.HasIndex(x => new
            {
                x.TargetUserId,
                x.OccurredAtUtc
            });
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
            // Null pairs are legitimate legacy reports. Coordinates are rounded in API.
            e.Property(x => x.Latitude);
            e.Property(x => x.Longitude);
            e.HasOne(x => x.Owner)
                .WithMany(x => x.Reports)
                .HasForeignKey(x => x.OwnerId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Only institution-approved points may become public.
        modelBuilder.Entity<PickupLocation>(e =>
        {
            e.ToTable("PickupLocations");
            e.HasKey(x => x.Id);

            e.Property(x => x.Name)
                .HasMaxLength(120)
                .IsRequired();

            e.Property(x => x.BuildingName)
                .HasMaxLength(120)
                .IsRequired();

            e.Property(x => x.FloorDescription)
                .HasMaxLength(80);

            e.Property(x => x.PublicDirections)
                .HasMaxLength(250);

            e.Property(x => x.OpeningHours)
                .HasMaxLength(120);

            e.Property(x => x.IsVerified)
                .HasDefaultValue(false);

            e.Property(x => x.IsActive)
                .HasDefaultValue(false);

            e.HasIndex(x => new
            {
                x.IsActive,
                x.IsVerified
            });

            e.HasIndex(x => x.BuildingName);
        });

        // Staff assignment does not automatically grant a role.
        modelBuilder.Entity<PickupLocationStaff>(e =>
        {
            e.ToTable("PickupLocationStaff");
            e.HasKey(x => x.Id);

            e.Property(x => x.IsActive)
                .HasDefaultValue(false);

            e.HasIndex(x => new
            {
                x.PickupLocationId,
                x.UserId
            }).IsUnique();

            e.HasIndex(x => new
            {
                x.UserId,
                x.IsActive
            });

            e.HasOne<PickupLocation>()
                .WithMany()
                .HasForeignKey(x => x.PickupLocationId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            e.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(x => x.AssignedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        // Private requester-to-pickup-point conversations.
        modelBuilder.Entity<PickupConversation>(e =>
        {
            e.ToTable("PickupConversations");
            e.HasKey(x => x.Id);
            e.Property(x => x.Status).HasConversion<int>().IsRequired();
            e.Property(x => x.CreatedAtUtc).IsRequired();
            e.HasIndex(x => new { x.PickupLocationId, x.RequesterId }).IsUnique();
            e.HasIndex(x => new { x.RequesterId, x.CreatedAtUtc });
            e.HasIndex(x => new { x.PickupLocationId, x.Status });
            e.HasOne<PickupLocation>().WithMany()
                .HasForeignKey(x => x.PickupLocationId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.RequesterId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PickupConversationMessage>(e =>
        {
            e.ToTable("PickupConversationMessages");
            e.HasKey(x => x.Id);
            e.Property(x => x.Body).HasMaxLength(500).IsRequired();
            e.Property(x => x.CreatedAtUtc).IsRequired();
            e.HasIndex(x => new { x.PickupConversationId, x.CreatedAtUtc, x.Id });
            e.HasOne<PickupConversation>().WithMany()
                .HasForeignKey(x => x.PickupConversationId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.SenderId)
                .OnDelete(DeleteBehavior.Restrict);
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

        // Recipient-scoped, content-free in-app notifications.
        modelBuilder.Entity<UserNotification>(e =>
        {
            e.ToTable("UserNotifications");
            e.HasKey(x => x.Id);
            e.Property(x => x.Kind).HasConversion<int>().IsRequired();
            e.Property(x => x.EventKey).HasMaxLength(100).IsRequired();
            e.Property(x => x.CreatedAtUtc).IsRequired();
            e.HasIndex(x => new { x.RecipientId, x.EventKey }).IsUnique();
            e.HasIndex(x => new { x.RecipientId, x.CreatedAtUtc, x.Id });
            e.HasIndex(x => new { x.RecipientId, x.ReadAtUtc });
            e.HasOne<AppUser>().WithMany()
                .HasForeignKey(x => x.RecipientId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ClaimHandoverToken>(e =>
        {
            e.ToTable("ClaimHandoverTokens");
            e.HasKey(x => x.OwnershipClaimId);
            e.Property(x => x.CodeSha256).HasMaxLength(64).IsRequired();
            e.Property(x => x.IssuedAtUtc).IsRequired();
            e.Property(x => x.ExpiresAtUtc).IsRequired();
            e.HasOne<OwnershipClaim>().WithOne()
                .HasForeignKey<ClaimHandoverToken>(x => x.OwnershipClaimId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OwnershipClaim>(e =>
        {
            e.HasKey(x => x.Id);

            // Keep the unfiltered relationship index for queries on all claims.
            e.HasIndex(x => x.FoundReportId);
            e.HasIndex(x => x.FoundReportId, UniqueWinningClaimIndex)
                .IsUnique()
                .HasDatabaseName(UniqueWinningClaimIndex)
                .HasFilter(FormattableString.Invariant(
                    $"\"Status\" IN ({(int)OwnershipClaimStatus.Approved}, {(int)OwnershipClaimStatus.Delivered})"));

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
