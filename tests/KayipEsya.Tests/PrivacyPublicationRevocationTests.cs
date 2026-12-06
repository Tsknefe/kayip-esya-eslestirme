using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PrivacyPublicationRevocationTests
{
    private static ItemReport Report(Guid owner, ReportStatus status = ReportStatus.Active,
        bool hidden = false, bool coordinates = true) => new()
    {
        OwnerId = owner, ReportType = ReportType.Lost, Status = status, IsHidden = hidden,
        Category = "Çanta", Title = "Synthetic report", Description = "Test only",
        LocationText = "Synthetic campus", Latitude = coordinates ? 38.024 : null,
        Longitude = coordinates ? 32.505 : null, OccurredAtUtc = DateTime.UtcNow
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WithdrawalAndCoordinateCleanupCommitOrRollbackTogether(bool commit)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync(ct);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync(ct);
        var a = new AppUser { Email = "revoke-a@example.test", DisplayName = "Synthetic A", PasswordHash = "test-only" };
        var b = new AppUser { Email = "revoke-b@example.test", DisplayName = "Synthetic B", PasswordHash = "test-only" };
        db.Users.AddRange(a,b);
        db.Reports.AddRange(Report(a.Id), Report(a.Id, ReportStatus.Cancelled),
            Report(a.Id, hidden:true), Report(a.Id, coordinates:false), Report(b.Id));
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        // Rehearse the transaction with draft evidence in an isolated fixture only.
        // No draft endpoint invokes this cleanup in the actual application.
        var purpose = PrivacyConsentPurpose.ApproximateLocationPublication;
        var doc = PrivacyConsentDraftCatalogue.Documents.Single(x => x.Purpose == purpose);
        var grant = await PrivacyConsentWriteService.RecordAsync(db,a.Id,purpose,
            PrivacyConsentAction.Grant,0,doc.Version,doc.Sha256,TimeProvider.System,ct);
        Assert.True(grant.Changed);
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var withdrawal = await PrivacyConsentWriteService.RecordAsync(db,a.Id,purpose,
                PrivacyConsentAction.Withdraw,1,null,null,TimeProvider.System,ct);
            Assert.True(withdrawal.Changed);
            Assert.Equal(3,await PrivacyPublicationRevocationService.ClearOwnedCoordinatesAsync(db,a.Id,ct));
            Assert.Equal(0,await PrivacyPublicationRevocationService.ClearOwnedCoordinatesAsync(db,a.Id,ct));
            if (commit) await tx.CommitAsync(ct);
            else await tx.RollbackAsync(ct);
        }
        db.ChangeTracker.Clear();
        var owned = await db.Reports.AsNoTracking().Where(r => r.OwnerId == a.Id).ToListAsync(ct);
        Assert.Equal(4,owned.Count);
        Assert.Equal(commit ? 0 : 3,owned.Count(r => r.Latitude.HasValue && r.Longitude.HasValue));
        Assert.Single(owned,r => r.IsHidden);
        Assert.Single(owned,r => r.Status == ReportStatus.Cancelled);
        var other = await db.Reports.AsNoTracking().SingleAsync(r => r.OwnerId == b.Id,ct);
        Assert.Equal(38.024,other.Latitude);
        Assert.Equal(32.505,other.Longitude);
        var ledger = await db.PrivacyConsentEvents.AsNoTracking().OrderBy(x=>x.Revision).ToListAsync(ct);
        Assert.Equal(commit ? 2 : 1,ledger.Count);
        Assert.Equal(commit ? PrivacyConsentAction.Withdraw : PrivacyConsentAction.Grant,ledger[^1].Action);

        if (commit)
        {
            var regrant = await PrivacyConsentWriteService.RecordAsync(db,a.Id,purpose,
                PrivacyConsentAction.Grant,2,doc.Version,doc.Sha256,TimeProvider.System,ct);
            Assert.True(regrant.Changed);
            Assert.False(await db.Reports.AnyAsync(r => r.OwnerId == a.Id &&
                (r.Latitude != null || r.Longitude != null),ct));
        }
    }

    [Fact]
    public async Task CleanupRequiresTransactionAndNonemptyOwner()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await PrivacyPublicationRevocationService.ClearOwnedCoordinatesAsync(db,Guid.NewGuid(),ct));
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await PrivacyPublicationRevocationService.ClearOwnedCoordinatesAsync(db,Guid.Empty,ct));
    }
}
