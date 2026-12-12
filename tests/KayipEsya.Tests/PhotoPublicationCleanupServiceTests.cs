using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PhotoPublicationCleanupServiceTests
{
    private static readonly DateTime Now =
        new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            "kayipesya-cleanup-" + Guid.NewGuid().ToString("N"));

        private readonly SqliteConnection connection =
            new("Data Source=:memory:;Foreign Keys=True");

        public Guid ReportId { get; private set; }
        public PhotoStorage Original { get; }
        public PhotoPublicationArtifactStorage Artifacts { get; }
        public PhotoPublicationCleanupService Cleanup { get; }

        public Fixture()
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["PhotoStorage:Root"] = Root
                    })
                .Build();

            Original = new PhotoStorage(configuration);
            Artifacts = new PhotoPublicationArtifactStorage(Original);
            Cleanup = new PhotoPublicationCleanupService(Artifacts);
        }

        public AppDbContext OpenDb() => new(
            new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(connection).Options);

        public async Task InitializeAsync(CancellationToken ct)
        {
            await connection.OpenAsync(ct);

            await using var db = OpenDb();
            await db.Database.EnsureCreatedAsync(ct);

            var owner = new AppUser
            {
                Email = "cleanup@example.test",
                DisplayName = "Synthetic",
                PasswordHash = "test-only"
            };

            var report = new ItemReport
            {
                OwnerId = owner.Id,
                Category = "Test",
                Title = "Synthetic report",
                Description = "Test only",
                LocationText = "Campus",
                OccurredAtUtc = Now
            };

            db.Users.Add(owner);
            db.Reports.Add(report);

            await db.SaveChangesAsync(ct);

            ReportId = report.Id;
        }

        public async Task RecordAsync(
            Guid generation, CancellationToken ct)
        {
            await using var db = OpenDb();

            db.PrivacyPhotoRevocations.Add(
                PrivacyPhotoRevocation.Record(
                    ReportId, generation, Now));

            await db.SaveChangesAsync(ct);
        }

        public async Task WriteArtifactAsync(
            Guid generation, CancellationToken ct)
        {
            string path = Artifacts.FullPath(
                ReportId, generation);

            Directory.CreateDirectory(
                Path.GetDirectoryName(path)!);

            // Synthetic bytes: test cleanup, not JPEG encoding.
            await File.WriteAllBytesAsync(
                path, new byte[] { 1, 2, 3 }, ct);
        }

        public async Task<PhotoPublicationCleanupResult> RunAsync(
            Guid generation, DateTime time, CancellationToken ct)
        {
            await using var db = OpenDb();

            return await Cleanup.CleanupAsync(
                db, ReportId, generation, time, ct);
        }

        public void Dispose()
        {
            connection.Dispose();

            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
    }

    [Fact]
    public async Task MissingMarkerNeverDeletesArtifact()
    {
        var ct = TestContext.Current.CancellationToken;
        using var f = new Fixture();

        await f.InitializeAsync(ct);

        var generation = Guid.NewGuid();

        await f.WriteArtifactAsync(generation, ct);

        Assert.Equal(
            PhotoPublicationCleanupResult.NotRecorded,
            await f.RunAsync(generation, Now, ct));

        Assert.True(File.Exists(
            f.Artifacts.FullPath(f.ReportId, generation)));
    }

    [Fact]
    public async Task RevokedGenerationDoesNotAffectOtherFiles()
    {
        var ct = TestContext.Current.CancellationToken;
        using var f = new Fixture();

        await f.InitializeAsync(ct);

        var oldGeneration = Guid.NewGuid();
        var newGeneration = Guid.NewGuid();

        await f.WriteArtifactAsync(oldGeneration, ct);
        await f.WriteArtifactAsync(newGeneration, ct);
        await f.RecordAsync(oldGeneration, ct);

        string original = f.Original.FullPath(f.ReportId);

        await File.WriteAllBytesAsync(
            original, new byte[] { 7, 8, 9 }, ct);

        Assert.Equal(
            PhotoPublicationCleanupResult.Completed,
            await f.RunAsync(
                oldGeneration, Now.AddSeconds(1), ct));

        Assert.False(File.Exists(
            f.Artifacts.FullPath(f.ReportId, oldGeneration)));

        Assert.Equal(
            new byte[] { 1, 2, 3 },
            await File.ReadAllBytesAsync(
                f.Artifacts.FullPath(
                    f.ReportId, newGeneration), ct));

        Assert.Equal(
            new byte[] { 7, 8, 9 },
            await File.ReadAllBytesAsync(original, ct));

        await using var db = f.OpenDb();

        var row = await db.PrivacyPhotoRevocations
            .SingleAsync(ct);

        Assert.Equal(oldGeneration, row.GenerationId);
        Assert.Equal(Now, row.RevokedAtUtc);
        Assert.Equal(
            Now.AddSeconds(1), row.CleanupCompletedAtUtc);
    }

    [Fact]
    public async Task CompletedMarkerRemainsAndRetryIsIdempotent()
    {
        var ct = TestContext.Current.CancellationToken;
        using var f = new Fixture();

        await f.InitializeAsync(ct);

        var generation = Guid.NewGuid();

        await f.WriteArtifactAsync(generation, ct);
        await f.RecordAsync(generation, ct);

        Assert.Equal(
            PhotoPublicationCleanupResult.Completed,
            await f.RunAsync(generation, Now.AddSeconds(1), ct));

        Assert.Equal(
            PhotoPublicationCleanupResult.AlreadyCompleted,
            await f.RunAsync(generation, Now.AddSeconds(2), ct));

        await using var db = f.OpenDb();

        var row = await db.PrivacyPhotoRevocations
            .SingleAsync(ct);

        Assert.Equal(
            Now.AddSeconds(1), row.CleanupCompletedAtUtc);

        Assert.Equal(generation, row.GenerationId);
    }

    [Fact]
    public async Task MissingStorageLeavesPendingMarkerForRetry()
    {
        var ct = TestContext.Current.CancellationToken;
        using var f = new Fixture();

        await f.InitializeAsync(ct);

        var generation = Guid.NewGuid();

        await f.RecordAsync(generation, ct);

        await Assert.ThrowsAnyAsync<IOException>(() =>
            f.RunAsync(generation, Now.AddSeconds(1), ct));

        await using (var db = f.OpenDb())
        {
            var row = await db.PrivacyPhotoRevocations
                .SingleAsync(ct);

            Assert.Null(row.CleanupCompletedAtUtc);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(
            f.Artifacts.FullPath(f.ReportId, generation))!);

        Assert.Equal(
            PhotoPublicationCleanupResult.Completed,
            await f.RunAsync(generation, Now.AddSeconds(2), ct));
    }

    [Fact]
    public async Task UncommittedRevocationCannotTriggerCleanup()
    {
        var ct = TestContext.Current.CancellationToken;
        using var f = new Fixture();

        await f.InitializeAsync(ct);

        var generation = Guid.NewGuid();

        await f.WriteArtifactAsync(generation, ct);

        await using var db = f.OpenDb();
        await using var transaction =
            await db.Database.BeginTransactionAsync(ct);

        db.PrivacyPhotoRevocations.Add(
            PrivacyPhotoRevocation.Record(
                f.ReportId, generation, Now));

        await db.SaveChangesAsync(ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            f.Cleanup.CleanupAsync(
                db, f.ReportId, generation, Now, ct));

        await transaction.RollbackAsync(ct);

        Assert.True(File.Exists(
            f.Artifacts.FullPath(f.ReportId, generation)));

        await using var verification = f.OpenDb();

        Assert.Empty(await verification.PrivacyPhotoRevocations
            .ToListAsync(ct));
    }
}