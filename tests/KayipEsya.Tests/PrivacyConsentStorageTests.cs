using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PrivacyConsentStorageTests
{
    private static readonly DateTime Now = new(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);
    private static readonly string Hash = new('a', 64);
    private const string Version = "review-draft-v1";

    private static PrivacyConsentEvent Event(Guid user, PrivacyConsentPurpose purpose,
        PrivacyConsentAction action = PrivacyConsentAction.Grant, int revision = 1)
        => PrivacyConsentEvent.Record(user, purpose, action, revision, Version, Hash, Now);

    [Fact]
    public void FactoryRejectsInvalidEvidence()
    {
        var id = Guid.NewGuid();
        Assert.ThrowsAny<ArgumentException>(() => Event(Guid.Empty, PrivacyConsentPurpose.LocalPhotoAnalysis));
        Assert.ThrowsAny<ArgumentException>(() => Event(id, (PrivacyConsentPurpose)0));
        Assert.ThrowsAny<ArgumentException>(() => Event(id, PrivacyConsentPurpose.LocalPhotoAnalysis, (PrivacyConsentAction)0));
        Assert.ThrowsAny<ArgumentException>(() => Event(id, PrivacyConsentPurpose.LocalPhotoAnalysis, revision: 0));
        Assert.ThrowsAny<ArgumentException>(() => PrivacyConsentEvent.Record(id,
            PrivacyConsentPurpose.LocalPhotoAnalysis, PrivacyConsentAction.Grant, 1, "", Hash, Now));
        Assert.ThrowsAny<ArgumentException>(() => PrivacyConsentEvent.Record(id,
            PrivacyConsentPurpose.LocalPhotoAnalysis, PrivacyConsentAction.Grant, 1, Version, new string('z', 64), Now));
        Assert.ThrowsAny<ArgumentException>(() => PrivacyConsentEvent.Record(id,
            PrivacyConsentPurpose.LocalPhotoAnalysis, PrivacyConsentAction.Grant, 1, Version, Hash,
            DateTime.SpecifyKind(Now, DateTimeKind.Unspecified)));
    }

    [Fact]
    public async Task ExistingRegistrationEvidenceDoesNotGrantAnyPurposeAndHistoryIsIsolated()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var conn = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await conn.OpenAsync(ct);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options);
        await db.Database.EnsureCreatedAsync(ct);
        var a = new AppUser { Email = "consent-a@example.test", DisplayName = "Synthetic A",
            PasswordHash = "test-only", Role = UserRole.User };
        var b = new AppUser { Email = "consent-b@example.test", DisplayName = "Synthetic B",
            PasswordHash = "test-only", Role = UserRole.User };
        db.Users.AddRange(a, b);
        db.RegistrationLegalAcceptances.Add(new RegistrationLegalAcceptance
        {
            UserId = a.Id, PrivacyNoticeVersion = Version, PrivacyNoticeSha256 = Hash,
            TermsVersion = Version, TermsSha256 = Hash, PrivacyAcknowledgedAtUtc = Now,
            TermsAcceptedAtUtc = Now, RecordedAtUtc = Now
        });
        await db.SaveChangesAsync(ct);
        Assert.Empty(await db.PrivacyConsentEvents.ToListAsync(ct));
        db.PrivacyConsentEvents.AddRange(
            Event(a.Id, PrivacyConsentPurpose.LocalPhotoAnalysis),
            Event(a.Id, PrivacyConsentPurpose.LocalPhotoAnalysis, PrivacyConsentAction.Withdraw, 2),
            Event(a.Id, PrivacyConsentPurpose.MaskedPhotoPublication),
            Event(b.Id, PrivacyConsentPurpose.LocalPhotoAnalysis));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        var history = await db.PrivacyConsentEvents.AsNoTracking()
            .Where(x => x.UserId == a.Id && x.Purpose == PrivacyConsentPurpose.LocalPhotoAnalysis)
            .OrderBy(x => x.Revision).ToListAsync(ct);
        Assert.Equal(new[] { PrivacyConsentAction.Grant, PrivacyConsentAction.Withdraw },
            history.Select(x => x.Action).ToArray());
        Assert.All(history, x => { Assert.Equal(Version, x.DocumentVersion); Assert.Equal(Hash, x.DocumentSha256); });
        Assert.Equal(4, await db.PrivacyConsentEvents.CountAsync(ct));
        db.PrivacyConsentEvents.Add(Event(a.Id, PrivacyConsentPurpose.LocalPhotoAnalysis));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        db.ChangeTracker.Clear();
        db.PrivacyConsentEvents.Add(Event(Guid.NewGuid(), PrivacyConsentPurpose.LocalPhotoAnalysis));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        db.ChangeTracker.Clear();
        Assert.Equal(4, await db.PrivacyConsentEvents.CountAsync(ct));
    }

    [Fact]
    public void BothProviderSnapshotsMustMatch()
    {
        using var sqlite = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        using var postgres = new PostgresAppDbContext(new DbContextOptionsBuilder<PostgresAppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Database=design_only;Username=design;Password=design_only").Options);
        // Model comparison only; does not connect to either database.
        Assert.False(sqlite.Database.HasPendingModelChanges());
        Assert.False(postgres.Database.HasPendingModelChanges());
    }
}
