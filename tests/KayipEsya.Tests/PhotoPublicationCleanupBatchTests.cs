using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PhotoPublicationCleanupBatchTests
{
    private static readonly DateTime Now =
        new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
            => new(Now.AddHours(1));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string root = Path.Combine(
            Path.GetTempPath(),
            "kayip-cleanup-batch-" + Guid.NewGuid().ToString("N"));

        private DbContextOptions<AppDbContext> options = null!;

        public Guid Owner { get; private set; }
        public Guid Report { get; private set; }

        public PhotoPublicationArtifactStorage Artifacts { get; private set; }
            = null!;

        public PhotoPublicationCleanupBatch Runner()
            => new(
                Db,
                new PhotoPublicationCleanupService(Artifacts),
                new FixedClock());

        public AppDbContext Db() => new(options);

        public async Task InitializeAsync(CancellationToken ct)
        {
            Directory.CreateDirectory(root);

            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(root, "isolated.db"),
                ForeignKeys = true,
                Pooling = false,
                DefaultTimeout = 10
            }.ToString();

            options = new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(connectionString)
                .Options;

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PhotoStorage:Root"] = Path.Combine(root, "photos")
                })
                .Build();

            Artifacts = new PhotoPublicationArtifactStorage(
                new PhotoStorage(config));

            await using var db = Db();

            await db.Database.EnsureCreatedAsync(ct);

            var owner = new AppUser
            {
                Email = "cleanup-batch@example.test",
                DisplayName = "Synthetic",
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

            db.Users.Add(owner);
            db.Reports.Add(report);

            await db.SaveChangesAsync(ct);

            Owner = owner.Id;
            Report = report.Id;
        }

        public async Task<Guid> StageAsync(CancellationToken ct)
        {
            var generation = Guid.NewGuid();

            var publication = PrivacyPhotoPublication.Stage(
                Report,
                Owner,
                generation,
                Guid.NewGuid(),
                "synthetic-controller",
                1,
                "fixture-v1",
                new string('a', 64),
                new string('b', 64),
                Now);

            await using var db = Db();

            await using var tx =
                await db.Database.BeginTransactionAsync(ct);

            await PrivacyPhotoPublicationService.StageAsync(
                db, publication, ct);

            await tx.CommitAsync(ct);

            return generation;
        }

        public async Task<Guid> RevokeAsync(
            int seconds,
            CancellationToken ct)
        {
            var generation = await StageAsync(ct);

            await using var db = Db();

            await using var tx =
                await db.Database.BeginTransactionAsync(ct);

            Assert.True(await PrivacyPhotoPublicationService.RevokeAsync(
                db,
                Owner,
                Report,
                generation,
                Now.AddSeconds(seconds),
                ct));

            await tx.CommitAsync(ct);

            return generation;
        }

        public async Task RecordOnlyAsync(
            Guid generation,
            CancellationToken ct)
        {
            await using var db = Db();

            db.PrivacyPhotoRevocations.Add(
                PrivacyPhotoRevocation.Record(
                    Report, generation, Now));

            await db.SaveChangesAsync(ct);
        }

        public string PathFor(Guid generation)
            => Artifacts.FullPath(Report, generation);

        public async Task WriteAsync(
            Guid generation,
            CancellationToken ct)
        {
            string path = PathFor(generation);

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            await File.WriteAllBytesAsync(
                path, new byte[] { 1, 2, 3 }, ct);
        }

        public async Task<int> PendingAsync(CancellationToken ct)
        {
            await using var db = Db();

            return await db.PrivacyPhotoRevocations
                .CountAsync(x => x.CleanupCompletedAtUtc == null, ct);
        }

        public void Dispose()
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task OnlyConsistentRevokedPublicationsAreCleaned()
    {
        var ct = TestContext.Current.CancellationToken;

        using var f = new Fixture();
        await f.InitializeAsync(ct);

        var revoked = await f.RevokeAsync(1, ct);
        var staged = await f.StageAsync(ct);
        var unbound = Guid.NewGuid();

        // Deliberately inconsistent and unbound marker fixtures.
        await f.RecordOnlyAsync(staged, ct);
        await f.RecordOnlyAsync(unbound, ct);

        await f.WriteAsync(revoked, ct);
        await f.WriteAsync(staged, ct);
        await f.WriteAsync(unbound, ct);

        var result = await f.Runner().RunAsync(ct: ct);

        Assert.Equal(1, result.Selected);
        Assert.Equal(1, result.Completed);
        Assert.Equal(0, result.Failed);

        Assert.False(File.Exists(f.PathFor(revoked)));
        Assert.True(File.Exists(f.PathFor(staged)));
        Assert.True(File.Exists(f.PathFor(unbound)));

        Assert.Equal(2, await f.PendingAsync(ct));

        await using var db = f.Db();

        Assert.Equal(3, await db.PrivacyPhotoRevocations.CountAsync(ct));
    }

    [Fact]
    public async Task FailedEntryDoesNotBlockLaterEntriesAndCanRetry()
    {
        var ct = TestContext.Current.CancellationToken;

        using var f = new Fixture();
        await f.InitializeAsync(ct);

        var first = await f.RevokeAsync(1, ct);
        var second = await f.RevokeAsync(2, ct);

        // Unexpected directory at the first artifact path.
        Directory.CreateDirectory(f.PathFor(first));
        await f.WriteAsync(second, ct);

        var runner = f.Runner();

        var failed = await runner.RunAsync(batchSize: 1, ct: ct);

        Assert.Equal(1, failed.Selected);
        Assert.Equal(1, failed.Failed);
        Assert.Equal(1, failed.NextOffset);
        Assert.Equal(2, await f.PendingAsync(ct));

        var next = await runner.RunAsync(
            batchSize: 1,
            offset: failed.NextOffset,
            ct: ct);

        Assert.Equal(1, next.Completed);
        Assert.False(File.Exists(f.PathFor(second)));

        var end = await runner.RunAsync(
            batchSize: 1,
            offset: next.NextOffset,
            ct: ct);

        Assert.Equal(0, end.Selected);
        Assert.Equal(0, end.NextOffset);

        Directory.Delete(f.PathFor(first));

        await f.WriteAsync(first, ct);

        // A new runner simulates another invocation after restart.
        var retried = await f.Runner().RunAsync(ct: ct);

        Assert.Equal(1, retried.Completed);
        Assert.Equal(0, retried.Failed);
        Assert.False(File.Exists(f.PathFor(first)));
        Assert.Equal(0, await f.PendingAsync(ct));
    }

    [Fact]
    public async Task MissingArtifactAfterInterruptedCleanupCanComplete()
    {
        var ct = TestContext.Current.CancellationToken;

        using var f = new Fixture();
        await f.InitializeAsync(ct);

        var generation = await f.RevokeAsync(1, ct);

        await f.WriteAsync(generation, ct);

        // Simulate a previous deletion followed by a failed DB update.
        File.Delete(f.PathFor(generation));

        Assert.Equal(1, await f.PendingAsync(ct));

        var recovered = await f.Runner().RunAsync(ct: ct);

        Assert.Equal(1, recovered.Completed);
        Assert.Equal(0, await f.PendingAsync(ct));

        var retry = await f.Runner().RunAsync(ct: ct);

        Assert.Equal(0, retry.Selected);

        await using var db = f.Db();

        var marker = await db.PrivacyPhotoRevocations.SingleAsync(ct);

        Assert.Equal(generation, marker.GenerationId);
        Assert.NotNull(marker.CleanupCompletedAtUtc);
    }

    [Fact]
    public async Task ConcurrentIndependentRunnersPreserveDurableState()
    {
        var ct = TestContext.Current.CancellationToken;

        using var f = new Fixture();
        await f.InitializeAsync(ct);

        var revoked = await f.RevokeAsync(1, ct);
        var unrelated = Guid.NewGuid();

        await f.WriteAsync(revoked, ct);
        await f.WriteAsync(unrelated, ct);

        var start = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var first = Task.Run(async () =>
        {
            await start.Task.WaitAsync(ct);
            return await f.Runner().RunAsync(ct: ct);
        }, ct);

        var second = Task.Run(async () =>
        {
            await start.Task.WaitAsync(ct);
            return await f.Runner().RunAsync(ct: ct);
        }, ct);

        start.SetResult(true);

        await Task.WhenAll(first, second);

        var final = await f.Runner().RunAsync(ct: ct);

        Assert.Equal(0, final.Failed);

        Assert.Equal(0, await f.PendingAsync(ct));
        Assert.False(File.Exists(f.PathFor(revoked)));

        Assert.Equal(
            new byte[] { 1, 2, 3 },
            await File.ReadAllBytesAsync(f.PathFor(unrelated), ct));

        await using var db = f.Db();

        var marker = await db.PrivacyPhotoRevocations.SingleAsync(ct);

        Assert.NotNull(marker.CleanupCompletedAtUtc);

        var publication = await db.PrivacyPhotoPublications.SingleAsync(ct);

        Assert.Equal(
            PrivacyPhotoPublicationState.Revoked,
            publication.State);
    }
}
