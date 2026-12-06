using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PrivacyPhotoRevocationStorageTests
{
    private static readonly DateTime Now = new(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void FactoryAndCompletionRejectInvalidInputs()
    {
        var report = Guid.NewGuid();
        var generation = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => PrivacyPhotoRevocation.Record(Guid.Empty, generation, Now));
        Assert.Throws<ArgumentException>(() => PrivacyPhotoRevocation.Record(report, Guid.Empty, Now));
        Assert.Throws<ArgumentException>(() => PrivacyPhotoRevocation.Record(report, generation,
            DateTime.SpecifyKind(Now, DateTimeKind.Unspecified)));
        var row = PrivacyPhotoRevocation.Record(report,generation,Now);
        Assert.Null(row.CleanupCompletedAtUtc);
        Assert.Throws<ArgumentOutOfRangeException>(() => row.MarkCleanupCompleted(Now.AddSeconds(-1)));
        Assert.True(row.MarkCleanupCompleted(Now.AddSeconds(1)));
        Assert.False(row.MarkCleanupCompleted(Now.AddSeconds(2)));
        Assert.Equal(Now.AddSeconds(1),row.CleanupCompletedAtUtc);
        Assert.Equal(Now,row.RevokedAtUtc);
    }

    [Fact]
    public async Task RevocationSurvivesFreshContextAndCompletionDoesNotRemoveMarker()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var conn = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await conn.OpenAsync(ct);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        Guid reportId, generation = Guid.NewGuid(), nextGeneration = Guid.NewGuid();
        await using (var db = new AppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync(ct);
            var owner = new AppUser { Email = "generation@example.test", DisplayName = "Synthetic", PasswordHash = "test-only" };
            var report = new ItemReport { OwnerId = owner.Id, Category = "Çanta",
                Title = "Synthetic report", Description = "Test only", LocationText = "Campus", OccurredAtUtc = Now };
            db.Users.Add(owner);
            db.Reports.Add(report);
            reportId = report.Id;
            db.PrivacyPhotoRevocations.Add(PrivacyPhotoRevocation.Record(reportId,generation,Now));
            await db.SaveChangesAsync(ct);
        }
        await using (var db = new AppDbContext(options))
        {
            var row = await db.PrivacyPhotoRevocations.SingleAsync(ct);
            Assert.Equal(generation,row.GenerationId);
            Assert.Null(row.CleanupCompletedAtUtc);
            Assert.True(row.MarkCleanupCompleted(Now.AddSeconds(1)));
            await db.SaveChangesAsync(ct);
        }
        await using (var db = new AppDbContext(options))
        {
            Assert.True(await db.PrivacyPhotoRevocations.AnyAsync(x => x.ReportId == reportId &&
                x.GenerationId == generation && x.CleanupCompletedAtUtc != null,ct));
            Assert.False(await db.PrivacyPhotoRevocations.AnyAsync(x => x.ReportId == reportId &&
                x.GenerationId == nextGeneration,ct));
            // Absence of a marker for a fresh generation is NOT an authorization.
            db.PrivacyPhotoRevocations.Add(PrivacyPhotoRevocation.Record(reportId,generation,Now));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }
        await using (var db = new AppDbContext(options))
        {
            Assert.Equal(1,await db.PrivacyPhotoRevocations.CountAsync(ct));
            db.Reports.Remove(await db.Reports.SingleAsync(ct));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        }
    }

    [Fact]
    public async Task UnknownReportCannotCreateCleanupMarker()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var conn = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await conn.OpenAsync(ct);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(conn).Options);
        await db.Database.EnsureCreatedAsync(ct);
        db.PrivacyPhotoRevocations.Add(PrivacyPhotoRevocation.Record(Guid.NewGuid(),Guid.NewGuid(),Now));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        db.ChangeTracker.Clear();
        Assert.Empty(await db.PrivacyPhotoRevocations.ToListAsync(ct));
    }
}
