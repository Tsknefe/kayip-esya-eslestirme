using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PrivacyPhotoPublicationTests
{
    private static readonly DateTime Now =
        new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);

    private static PrivacyPhotoPublication Make(
        Guid report,
        Guid owner,
        Guid? generation = null,
        int revision = 1,
        string version = "fixture-policy-v1",
        string? hash = null)
        => PrivacyPhotoPublication.Stage(
            report,
            owner,
            generation ?? Guid.NewGuid(),
            Guid.NewGuid(),
            "synthetic-controller",
            revision,
            version,
            new string('a', 64),
            hash ?? new string('b', 64),
            Now);

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection connection =
            new("Data Source=:memory:;Foreign Keys=True");

        private DbContextOptions<AppDbContext> options = null!;

        public Guid Owner { get; private set; }
        public Guid OtherOwner { get; private set; }
        public Guid Report { get; private set; }

        public AppDbContext Db() => new(options);

        public async Task InitializeAsync(CancellationToken ct)
        {
            await connection.OpenAsync(ct);

            options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(connection).Options;

            await using var db = Db();

            await db.Database.EnsureCreatedAsync(ct);

            var owner = new AppUser
            {
                Email = "publication-a@example.test",
                DisplayName = "Synthetic A",
                PasswordHash = "test-only"
            };

            var other = new AppUser
            {
                Email = "publication-b@example.test",
                DisplayName = "Synthetic B",
                PasswordHash = "test-only"
            };

            var report = new ItemReport
            {
                OwnerId = owner.Id,
                Category = "Bag",
                Title = "Synthetic report",
                Description = "Test only",
                LocationText = "Campus",
                OccurredAtUtc = Now
            };

            db.Users.AddRange(owner, other);
            db.Reports.Add(report);

            await db.SaveChangesAsync(ct);

            Owner = owner.Id;
            OtherOwner = other.Id;
            Report = report.Id;
        }

        public async Task StageAsync(
            PrivacyPhotoPublication publication,
            CancellationToken ct)
        {
            await using var db = Db();

            await using var tx =
                await db.Database.BeginTransactionAsync(ct);

            await PrivacyPhotoPublicationService.StageAsync(
                db, publication, ct);

            await tx.CommitAsync(ct);
        }

        public ValueTask DisposeAsync() => connection.DisposeAsync();
    }

    [Fact]
    public void RejectsInvalidEvidenceAndDraftVersion()
    {
        var report = Guid.NewGuid();
        var owner = Guid.NewGuid();

        Assert.Throws<ArgumentException>(() =>
            Make(report, owner, Guid.Empty));

        Assert.Throws<ArgumentException>(() =>
            Make(report, owner, version: "review-draft-v2"));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Make(report, owner, revision: 0));

        Assert.Throws<ArgumentException>(() =>
            Make(report, owner, hash: "invalid"));

        var publication = Make(report, owner);

        Assert.Equal(
            PrivacyPhotoPublicationState.Staged,
            publication.State);

        Assert.Equal(
            PrivacyConsentPurpose.MaskedPhotoPublication,
            publication.Purpose);

        Assert.Null(publication.RevokedAtUtc);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            publication.Revoke(Now.AddSeconds(-1)));
    }

    [Fact]
    public async Task StagingRejectsWrongOwnerAndExistingRevocation()
    {
        var ct = TestContext.Current.CancellationToken;

        await using var f = new Fixture();
        await f.InitializeAsync(ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            f.StageAsync(Make(f.Report, f.OtherOwner), ct));

        var generation = Guid.NewGuid();

        await using (var db = f.Db())
        {
            db.PrivacyPhotoRevocations.Add(
                PrivacyPhotoRevocation.Record(
                    f.Report, generation, Now));

            await db.SaveChangesAsync(ct);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            f.StageAsync(Make(f.Report, f.Owner, generation), ct));

        await using var check = f.Db();

        Assert.Empty(
            await check.PrivacyPhotoPublications.ToListAsync(ct));

        Assert.Equal(
            1, await check.PrivacyPhotoRevocations.CountAsync(ct));
    }

    [Fact]
    public async Task UniqueCurrentPublicationAndGenerationAreEnforced()
    {
        var ct = TestContext.Current.CancellationToken;

        await using var f = new Fixture();
        await f.InitializeAsync(ct);

        var first = Make(f.Report, f.Owner);

        await f.StageAsync(first, ct);

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            f.StageAsync(Make(f.Report, f.Owner), ct));

        await using (var db = f.Db())
        {
            await using var tx =
                await db.Database.BeginTransactionAsync(ct);

            Assert.True(await PrivacyPhotoPublicationService.RevokeAsync(
                db, f.Owner, f.Report, first.GenerationId,
                Now.AddSeconds(1), ct));

            await tx.CommitAsync(ct);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            f.StageAsync(
                Make(f.Report, f.Owner, first.GenerationId, revision: 2),
                ct));

        // A new generation is a distinct staged record, not a republication.
        var next = Make(f.Report, f.Owner, revision: 2);

        await f.StageAsync(next, ct);

        await using var check = f.Db();

        Assert.Equal(2,
            await check.PrivacyPhotoPublications.CountAsync(ct));

        Assert.True(await check.PrivacyPhotoPublications.AnyAsync(
            x => x.GenerationId == first.GenerationId &&
                 x.State == PrivacyPhotoPublicationState.Revoked, ct));

        Assert.True(await check.PrivacyPhotoPublications.AnyAsync(
            x => x.GenerationId == next.GenerationId &&
                 x.State == PrivacyPhotoPublicationState.Staged, ct));

        Assert.Equal(
            1, await check.PrivacyPhotoRevocations.CountAsync(ct));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RevocationAndMarkerCommitOrRollbackTogether(
        bool commit)
    {
        var ct = TestContext.Current.CancellationToken;

        await using var f = new Fixture();
        await f.InitializeAsync(ct);

        var publication = Make(f.Report, f.Owner);

        await f.StageAsync(publication, ct);

        await using (var db = f.Db())
        {
            await using var tx =
                await db.Database.BeginTransactionAsync(ct);

            Assert.True(await PrivacyPhotoPublicationService.RevokeAsync(
                db, f.Owner, f.Report, publication.GenerationId,
                Now.AddSeconds(1), ct));

            if (commit)
                await tx.CommitAsync(ct);
            else
                await tx.RollbackAsync(ct);
        }

        await using var check = f.Db();

        var persisted = await check.PrivacyPhotoPublications
            .AsNoTracking().SingleAsync(ct);

        Assert.Equal(
            commit
                ? PrivacyPhotoPublicationState.Revoked
                : PrivacyPhotoPublicationState.Staged,
            persisted.State);

        var markers = await check.PrivacyPhotoRevocations
            .AsNoTracking().ToListAsync(ct);

        if (commit)
        {
            var marker = Assert.Single(markers);

            Assert.Equal(publication.GenerationId, marker.GenerationId);
            Assert.Equal(f.Report, marker.ReportId);
            Assert.Equal(persisted.RevokedAtUtc, marker.RevokedAtUtc);
            Assert.Null(marker.CleanupCompletedAtUtc);

            await using var retry = f.Db();

            await using var tx =
                await retry.Database.BeginTransactionAsync(ct);

            Assert.False(await PrivacyPhotoPublicationService.RevokeAsync(
                retry, f.Owner, f.Report, publication.GenerationId,
                Now.AddSeconds(2), ct));

            await tx.CommitAsync(ct);
        }
        else
        {
            Assert.Empty(markers);
            Assert.Null(persisted.RevokedAtUtc);
        }
    }

    [Fact]
    public async Task OtherOwnerCannotRevokePublication()
    {
        var ct = TestContext.Current.CancellationToken;

        await using var f = new Fixture();
        await f.InitializeAsync(ct);

        var publication = Make(f.Report, f.Owner);

        await f.StageAsync(publication, ct);

        await using (var db = f.Db())
        {
            await using var tx =
                await db.Database.BeginTransactionAsync(ct);

            Assert.False(await PrivacyPhotoPublicationService.RevokeAsync(
                db, f.OtherOwner, f.Report, publication.GenerationId,
                Now.AddSeconds(1), ct));

            await tx.CommitAsync(ct);
        }

        await using var check = f.Db();

        Assert.Equal(
            PrivacyPhotoPublicationState.Staged,
            (await check.PrivacyPhotoPublications.SingleAsync(ct)).State);

        Assert.Empty(
            await check.PrivacyPhotoRevocations.ToListAsync(ct));
    }

    [Fact]
    public async Task BothOperationsRequireExplicitTransaction()
    {
        var ct = TestContext.Current.CancellationToken;

        await using var f = new Fixture();
        await f.InitializeAsync(ct);

        var publication = Make(f.Report, f.Owner);

        await using var db = f.Db();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PrivacyPhotoPublicationService.StageAsync(
                db, publication, ct));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PrivacyPhotoPublicationService.RevokeAsync(
                db, f.Owner, f.Report, publication.GenerationId,
                Now.AddSeconds(1), ct));

        Assert.Empty(
            await db.PrivacyPhotoPublications.ToListAsync(ct));

        Assert.Empty(
            await db.PrivacyPhotoRevocations.ToListAsync(ct));
    }
}
