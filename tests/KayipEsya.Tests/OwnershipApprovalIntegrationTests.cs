using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using KayipEsya.Api.Contracts;
using KayipEsya.Api.Data;
using KayipEsya.Api.Endpoints;
using KayipEsya.Api.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using KayipEsya.Api.Services;

namespace KayipEsya.Tests;

public sealed class OwnershipApprovalIntegrationTests
{
    [Fact]
    public async Task ReviewsAllowOneWinnerPerFoundReportAndIndependentWinners()
    {
        await using var fixture = await Fixture.StartAsync();
        using var first = await fixture.ReviewAsync(fixture.First);
        using var second = await fixture.ReviewAsync(fixture.Second);
        using var independent = await fixture.ReviewAsync(fixture.Independent);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(HttpStatusCode.OK, independent.StatusCode);
        await using var db = fixture.CreateContext();
        Assert.Equal(2, await db.UserNotifications.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(OwnershipClaimStatus.Pending, (await db.OwnershipClaims.FindAsync([fixture.Second], TestContext.Current.CancellationToken))!.Status);
    }

    [Fact]
    public async Task ConcurrentReviewsCommitExactlyOneWinnerAndOneNotification()
    {
        await using var fixture = await Fixture.StartAsync(forceOverlap: true);
        var responses = await Task.WhenAll(fixture.ReviewAsync(fixture.First), fixture.ReviewAsync(fixture.Second));
        using var first = responses[0];
        using var second = responses[1];
        Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict },
            responses.Select(r => r.StatusCode).Order().ToArray());
        await using var db = fixture.CreateContext();
        var claims = await db.OwnershipClaims.Where(c => c.Id == fixture.First || c.Id == fixture.Second)
            .ToListAsync(TestContext.Current.CancellationToken);
        var winner = Assert.Single(claims, c => c.Status == OwnershipClaimStatus.Approved);
        var loser = Assert.Single(claims, c => c.Status == OwnershipClaimStatus.Pending);
        Assert.Null(loser.ReviewedAtUtc);
        Assert.Null(loser.ReviewerId);
        var notification = Assert.Single(await db.UserNotifications.ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(winner.Id, notification.ResourceId);
        Assert.Equal(winner.RequesterId, notification.RecipientId);
        if (fixture.IsPostgres) Assert.Equal(2, fixture.BarrierArrivals);
    }

    [Fact]
    public async Task ThreeConcurrentReviewsLeaveTwoPendingAndOneNotification()
    {
        await using var fixture = await Fixture.StartAsync(forceOverlap: true, thirdContender: true);
        var responses = await Task.WhenAll(fixture.ReviewAsync(fixture.First),
            fixture.ReviewAsync(fixture.Second), fixture.ReviewAsync(fixture.Third));
        try
        {
            Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.Conflict },
                responses.Select(response => response.StatusCode).Order().ToArray());
            await using var db = fixture.CreateContext();
            Guid[] contenders = [fixture.First, fixture.Second, fixture.Third];
            var claims = await db.OwnershipClaims.Where(claim => contenders.Contains(claim.Id))
                .ToListAsync(TestContext.Current.CancellationToken);
            var winner = Assert.Single(claims, claim => claim.Status == OwnershipClaimStatus.Approved);
            Assert.Equal(2, claims.Count(claim => claim.Status == OwnershipClaimStatus.Pending));
            var notice = Assert.Single(await db.UserNotifications.ToListAsync(TestContext.Current.CancellationToken));
            Assert.Equal(winner.Id, notice.ResourceId);
            if (fixture.IsPostgres) Assert.Equal(3, fixture.BarrierArrivals);
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }
    }

    [Fact]
    public async Task DeliveredClaimRetainsItsUniqueSlot()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync();
        using var approved = await fixture.ReviewAsync(fixture.First);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        await using var db = fixture.CreateContext();
        var winner = (await db.OwnershipClaims.FindAsync([fixture.First], ct))!;
        await fixture.DeliverAsync(winner);
        await db.Entry(winner).ReloadAsync(ct);
        Assert.Equal(OwnershipClaimStatus.Delivered, winner.Status);
        Assert.NotNull((await db.ClaimHandoverTokens.FindAsync([winner.Id], ct))!.ConsumedAtUtc);
        Assert.Equal(2, await db.UserNotifications.CountAsync(ct));
        using var competing = await fixture.ReviewAsync(fixture.Second);
        Assert.Equal(HttpStatusCode.Conflict, competing.StatusCode);
        var loser = (await db.OwnershipClaims.FindAsync([fixture.Second], ct))!;
        loser.Status = OwnershipClaimStatus.Approved;
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
    }

    [Fact]
    public async Task UnrelatedNotificationConflictPropagatesAndRollsBackReview()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync();
        await using (var seed = fixture.CreateContext())
        {
            var claim = (await seed.OwnershipClaims.FindAsync([fixture.First], ct))!;
            seed.UserNotifications.Add(new()
            {
                RecipientId = claim.RequesterId,
                Kind = UserNotificationKind.ClaimReviewed,
                ResourceId = claim.Id,
                EventKey = $"claim:{claim.Id:N}:reviewed"
            });
            await seed.SaveChangesAsync(ct);
        }

        using var failure = await fixture.ReviewAsync(fixture.First);
        Assert.Equal(HttpStatusCode.InternalServerError, failure.StatusCode);
        await using var db = fixture.CreateContext();
        var untouched = (await db.OwnershipClaims.FindAsync([fixture.First], ct))!;
        Assert.Equal(OwnershipClaimStatus.Pending, untouched.Status);
        Assert.Null(untouched.ReviewedAtUtc);
        Assert.Null(untouched.ReviewerId);
        Assert.Equal(1, await db.UserNotifications.CountAsync(ct));
    }

    [Fact]
    public async Task UnrelatedUniqueViolationInReviewUpdateIsNotAConflict()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE UNIQUE INDEX "UX_SyntheticReviewer" ON "OwnershipClaims" ("ReviewerId");
            """, ct);

        using var first = await fixture.ReviewAsync(fixture.First);
        using var unrelated = await fixture.ReviewAsync(fixture.Independent);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, unrelated.StatusCode);
        Assert.Equal(OwnershipClaimStatus.Pending, (await db.OwnershipClaims.FindAsync([fixture.Independent], ct))!.Status);
        Assert.Equal(1, await db.UserNotifications.CountAsync(ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MigrationPreflightRejectsExistingConflictsWithoutChangingRows(bool manualScript)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(previousMigration: true);
        await using var db = fixture.CreateContext();
        var claims = await db.OwnershipClaims.OrderBy(c => c.Id).ToListAsync(ct);
        claims.Single(c => c.Id == fixture.First).Status = OwnershipClaimStatus.Approved;
        claims.Single(c => c.Id == fixture.Second).Status = OwnershipClaimStatus.Delivered;
        await db.SaveChangesAsync(ct);

        var range = OwnershipMigrationRange(db);
        var expectedPending = db.Database.GetMigrations()
            .SkipWhile(m => m != range.Target).ToArray();

        Assert.NotEmpty(expectedPending);

        string? script = manualScript ? db.GetService<IMigrator>().GenerateScript(
            range.Previous, range.Target, fixture.IsPostgres ?
                MigrationsSqlGenerationOptions.Idempotent : MigrationsSqlGenerationOptions.Default) : null;
        Task ApplyAsync(AppDbContext context) => script is null
            ? context.GetService<IMigrator>().MigrateAsync(range.Target, ct)
            : context.Database.ExecuteSqlRawAsync(script, ct);

        var failure = await Record.ExceptionAsync(() => ApplyAsync(db));
        Assert.NotNull(failure);
        Assert.Contains(fixture.IsPostgres ? "multiple Approved or Delivered claims" :
            "ResolveDuplicateWinningOwnershipClaimsBeforeMigration", failure.Message);

        await using var check = fixture.CreateContext();
        Assert.Equal(expectedPending, (await check.Database.GetPendingMigrationsAsync(ct)).ToArray());
        Assert.Equal(1, await check.OwnershipClaims.CountAsync(c => c.Status == OwnershipClaimStatus.Approved, ct));
        Assert.Equal(1, await check.OwnershipClaims.CountAsync(c => c.Status == OwnershipClaimStatus.Delivered, ct));
        Assert.Equal(3, await check.OwnershipClaims.CountAsync(ct));

        // Resolve only the synthetic conflict and apply the same migration again.
        await check.OwnershipClaims.Where(c => c.Id == fixture.Second)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.Status, OwnershipClaimStatus.Pending), ct);
        await ApplyAsync(check);
        Assert.Equal(expectedPending.Skip(1).ToArray(),
            (await check.Database.GetPendingMigrationsAsync(ct)).ToArray());

        if (manualScript && fixture.IsPostgres) await ApplyAsync(check);

        await check.Database.MigrateAsync(ct);
        Assert.Empty(await check.Database.GetPendingMigrationsAsync(ct));

        await Assert.ThrowsAnyAsync<DbException>(async () =>
            await check.OwnershipClaims.Where(c => c.Id == fixture.Second)
                .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.Status, OwnershipClaimStatus.Delivered), ct));
    }

    [Fact]
    public void BothSnapshotsAndMigrationScriptsMatchTheIndex()
    {
        using var sqlite = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        using var pg = new PostgresAppDbContext(new DbContextOptionsBuilder<PostgresAppDbContext>()
            .UseNpgsql("Host=/nonexistent/p02-offline;Database=p02_synthetic").Options);
        foreach (var db in new AppDbContext[] { sqlite, pg })
        {
            Assert.False(db.Database.HasPendingModelChanges());
            var range = OwnershipMigrationRange(db);
            var options = db.Database.IsNpgsql() ? MigrationsSqlGenerationOptions.Idempotent :
                MigrationsSqlGenerationOptions.Default;
            string sql = db.GetService<IMigrator>().GenerateScript(range.Previous, range.Target, options);
            Assert.Contains("CREATE UNIQUE INDEX \"" + AppDbContext.UniqueWinningClaimIndex + "\"", sql);
            Assert.Contains("WHERE \"Status\" IN (1, 4)", sql);
            Assert.Contains("DROP INDEX", db.GetService<IMigrator>().GenerateScript(range.Target, range.Previous));
        }
    }

    private static (string Previous, string Target) OwnershipMigrationRange(AppDbContext db)
    {
        var migrations = db.Database.GetMigrations().ToArray();

        string target = db.Database.IsNpgsql()
            ? "20261121160000_PostgresUniqueWinningOwnershipClaim"
            : "20261121160000_AddUniqueWinningOwnershipClaim";

        int index = Array.IndexOf(migrations, target);

        Assert.True(index > 0);

        return (migrations[index - 1], target);
    }

    private sealed class HistoricalSeedContext(
        DbContextOptions<HistoricalSeedContext> options)
        : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<AppUser>()
                .Ignore(x => x.StudentNumber);
        }
    }

    private static AppDbContext CreateHistoricalSeedContext(AppDbContext db)
    {
        var options = new DbContextOptionsBuilder<HistoricalSeedContext>();

        if (db.Database.IsNpgsql())
            options.UseNpgsql(db.Database.GetConnectionString()!);
        else
            options.UseSqlite(db.Database.GetConnectionString()!);

        return new HistoricalSeedContext(options.Options);
    }

    private static async Task<(ItemReport Lost, ItemReport Found)> SeedClosePairAsync(Fixture fixture, bool hidden = false)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = fixture.CreateContext();
        var lost = new ItemReport { Owner = new AppUser { Email = "lifecycle-lost@example.test" },
            ReportType = ReportType.Lost, Title = "Blue pen", Category = "Kirtasiye",
            LocationText = "Campus", IsHidden = hidden, OccurredAtUtc = DateTime.UtcNow };
        var found = new ItemReport { Owner = new AppUser { Email = "lifecycle-found@example.test" },
            ReportType = ReportType.Found, Title = lost.Title, Category = lost.Category,
            LocationText = lost.LocationText, OccurredAtUtc = lost.OccurredAtUtc };
        db.AddRange(lost, found);
        await db.SaveChangesAsync(ct);
        return (lost, found);
    }

    [Theory]
    [InlineData(ReportStatus.Resolved)]
    [InlineData(ReportStatus.Cancelled)]
    public async Task OwnerCanCloseOnceButCannotReopenOrChangeTerminalState(ReportStatus target)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync();
        var (lost, found) = await SeedClosePairAsync(fixture);
        using var outsider = await fixture.ChangeReportStatusAsync(lost.Id, found.OwnerId, target);
        using var invalid = await fixture.ChangeReportStatusAsync(lost.Id, lost.OwnerId, (ReportStatus)999);
        using var closed = await fixture.ChangeReportStatusAsync(lost.Id, lost.OwnerId, target);
        using var repeated = await fixture.ChangeReportStatusAsync(lost.Id, lost.OwnerId, target);
        using var reopened = await fixture.ChangeReportStatusAsync(lost.Id, lost.OwnerId, ReportStatus.Active);
        using var other = await fixture.ChangeReportStatusAsync(lost.Id, lost.OwnerId,
            target == ReportStatus.Resolved ? ReportStatus.Cancelled : ReportStatus.Resolved);
        Assert.Equal(HttpStatusCode.NotFound, outsider.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, reopened.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
        await using var db = fixture.CreateContext();
        Assert.Equal(target, (await db.Reports.FindAsync([lost.Id], ct))!.Status);
        Assert.Equal(ReportStatus.Active, (await db.Reports.FindAsync([found.Id], ct))!.Status);
        Assert.Empty(await db.UserNotifications.ToListAsync(ct));
    }

    [Fact]
    public async Task HiddenReportCannotBeClosedByOwner()
    {
        await using var fixture = await Fixture.StartAsync();
        var (lost, _) = await SeedClosePairAsync(fixture, hidden: true);
        using var response = await fixture.ChangeReportStatusAsync(lost.Id, lost.OwnerId, ReportStatus.Cancelled);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task PendingAndApprovedClaimsPreventBothOwnersFromClosing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync();
        var (lost, found) = await SeedClosePairAsync(fixture);
        Assert.True(OwnershipClaimRules.CanCreate(lost, found, lost.OwnerId));
        using var created = await fixture.CreateClaimAsync(lost.Id, found.Id, lost.OwnerId);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        await using var db = fixture.CreateContext();
        var claim = await db.OwnershipClaims.SingleAsync(c => c.LostReportId == lost.Id, ct);
        using var pendingLost = await fixture.ChangeReportStatusAsync(lost.Id, lost.OwnerId, ReportStatus.Cancelled);
        using var pendingFound = await fixture.ChangeReportStatusAsync(found.Id, found.OwnerId, ReportStatus.Resolved);
        Assert.Equal(HttpStatusCode.Conflict, pendingLost.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, pendingFound.StatusCode);
        // Seed the approved state without changing the production reviewer identity.
        claim.Status = OwnershipClaimStatus.Approved;
        claim.ReviewerId = found.OwnerId;
        await db.SaveChangesAsync(ct);
        using var approvedLost = await fixture.ChangeReportStatusAsync(lost.Id, lost.OwnerId, ReportStatus.Resolved);
        using var approvedFound = await fixture.ChangeReportStatusAsync(found.Id, found.OwnerId, ReportStatus.Cancelled);
        Assert.Equal(HttpStatusCode.Conflict, approvedLost.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, approvedFound.StatusCode);
        Assert.Equal(1, await db.UserNotifications.CountAsync(ct));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcurrentClaimCreationAndClosureCannotBothSucceed(bool closeLost)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(forceReportOverlap: true);
        var (lost, found) = await SeedClosePairAsync(fixture);
        var closing = closeLost ? lost : found;
        var results = await Task.WhenAll(
            fixture.CreateClaimAsync(lost.Id, found.Id, lost.OwnerId),
            fixture.ChangeReportStatusAsync(closing.Id, closing.OwnerId, ReportStatus.Cancelled));
        if (fixture.IsPostgres) Assert.True(fixture.BarrierArrivals >= 2);
        using var created = results[0];
        using var closed = results[1];
        await using var db = fixture.CreateContext();
        var report = (await db.Reports.FindAsync([closing.Id], ct))!;
        var claims = await db.OwnershipClaims.Where(c => c.LostReportId == lost.Id).ToListAsync(ct);
        if (created.StatusCode == HttpStatusCode.Created)
        {
            Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
            Assert.Equal(ReportStatus.Active, report.Status);
            Assert.Single(claims);
            Assert.Equal(1, await db.UserNotifications.CountAsync(ct));
        }
        else
        {
            Assert.Equal(HttpStatusCode.BadRequest, created.StatusCode);
            Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
            Assert.Equal(ReportStatus.Cancelled, report.Status);
            Assert.Empty(claims);
            Assert.Empty(await db.UserNotifications.ToListAsync(ct));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClaimCreationAndIdentityEditHaveConsistentOrdering(bool editLost)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(forceReportOverlap: true);
        var (lost, found) = await SeedClosePairAsync(fixture);
        var edited = editLost ? lost : found;
        const string newTitle = "Blue writing pen";
        var responses = await Task.WhenAll(
            fixture.CreateClaimAsync(lost.Id, found.Id, lost.OwnerId),
            fixture.EditIdentityAsync(edited, newTitle));
        if (fixture.IsPostgres) Assert.True(fixture.BarrierArrivals >= 2);
        using var created = responses[0];
        using var edit = responses[1];
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Contains(edit.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });
        await using var db = fixture.CreateContext();
        var stored = (await db.Reports.FindAsync([edited.Id], ct))!;
        Assert.Equal(edit.StatusCode == HttpStatusCode.OK ? newTitle : edited.Title, stored.Title);
        Assert.Single(await db.OwnershipClaims.Where(c => c.LostReportId == lost.Id).ToListAsync(ct));
        Assert.Equal(1, await db.UserNotifications.CountAsync(ct));
        using var forbidden = await fixture.EditIdentityAsync(stored, "Another blue pen");
        Assert.Equal(HttpStatusCode.Conflict, forbidden.StatusCode);
        await db.Entry(stored).ReloadAsync(ct);
        Assert.Equal(edit.StatusCode == HttpStatusCode.OK ? newTitle : edited.Title, stored.Title);
    }

    [Fact]
    public async Task IdentityEditAfterClosureIsRejectedAndDoesNotChangeReport()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync();
        var (lost, _) = await SeedClosePairAsync(fixture);
        using var closed = await fixture.ChangeReportStatusAsync(lost.Id, lost.OwnerId, ReportStatus.Cancelled);
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        using var edited = await fixture.EditIdentityAsync(lost, "Blue writing pen");
        Assert.Equal(HttpStatusCode.Conflict, edited.StatusCode);
        await using var db = fixture.CreateContext();
        var stored = (await db.Reports.FindAsync([lost.Id], ct))!;
        Assert.Equal(lost.Title, stored.Title);
        Assert.Equal(ReportStatus.Cancelled, stored.Status);
    }

    [Fact]
    public async Task ConcurrentDistinctClosureRequestsCommitOnlyOneTerminalState()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(forceReportOverlap: true);
        var (lost, _) = await SeedClosePairAsync(fixture);
        var responses = await Task.WhenAll(
            fixture.ChangeReportStatusAsync(lost.Id, lost.OwnerId, ReportStatus.Resolved),
            fixture.ChangeReportStatusAsync(lost.Id, lost.OwnerId, ReportStatus.Cancelled));
        if (fixture.IsPostgres) Assert.True(fixture.BarrierArrivals >= 2);
        using var resolved = responses[0];
        using var cancelled = responses[1];
        Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict },
            responses.Select(response => response.StatusCode).Order().ToArray());
        await using var db = fixture.CreateContext();
        Assert.Equal(resolved.StatusCode == HttpStatusCode.OK ? ReportStatus.Resolved : ReportStatus.Cancelled,
            (await db.Reports.FindAsync([lost.Id], ct))!.Status);
        Assert.Empty(await db.UserNotifications.ToListAsync(ct));
    }

    private sealed class WriteBarrier(int expectedArrivals, string table = "OwnershipClaims") : DbCommandInterceptor
    {
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int arrivals;
        public int Arrivals => Volatile.Read(ref arrivals);

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith($"UPDATE \"{table}\"", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref arrivals) == expectedArrivals) release.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }
            return result;
        }
    }

    [Fact]
    public async Task MatchingEndpointsAgreeAndCachedCandidatesAreRechecked()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var fixture = await Fixture.StartAsync(enableMatchCache: true);
        var requester = new AppUser { Email = "mouse-lost@example.test" };
        var finder = new AppUser { Email = "mouse-found@example.test" };
        var date = new DateTime(2026, 10, 24, 9, 0, 0, DateTimeKind.Utc);

        ItemReport Report(AppUser actor, ReportType type, string title, string location) => new()
        {
            Owner = actor, ReportType = type, Title = title, LocationText = location,
            Brand = "Logitech", Color = "Siyah", Category = "Elektronik", OccurredAtUtc = date
        };
        var lost = Report(requester, ReportType.Lost, "Siyah kablosuz Mouse", "Kampüs Merkez Kütüphanesi");
        var found = Report(finder, ReportType.Found, "Logitech bilgisayar faresi", "Kampüs Merkez Kütüphanesi Girişi");
        var keyboard = Report(finder, ReportType.Found, "Logitech kablosuz klavye", found.LocationText);
        var hidden = Report(finder, ReportType.Found, "Siyah Logitech mouse", lost.LocationText);
        hidden.IsHidden = true;
        await using var db = fixture.CreateContext();
        db.Reports.AddRange(lost, found, keyboard, hidden);
        await db.SaveChangesAsync(ct);

        string cacheSuffix = $"{requester.Id:N}:{lost.Id:N}:0.45:10";
        await fixture.MatchStore.SetStringAsync("matches:v3:" + cacheSuffix, "[]", ct);
        await fixture.MatchStore.SetStringAsync("matches:v4:" + cacheSuffix, "[]", ct);
        var text = Assert.Single(await Read<MatchResponse[]>("matches"));
        Assert.NotNull(await fixture.MatchStore.GetStringAsync("matches:v3:phase5.37:" + cacheSuffix, ct));
        Assert.Equal(found.Id, text.Candidate.Id);
        Assert.Equal(0.885, text.Score);
        var hybrid = Assert.Single(await Read<HybridMatchResponse[]>("hybrid-matches"));
        Assert.Equal(text.Candidate, hybrid.Candidate);
        Assert.Equal(text.Score, hybrid.Score);
        Assert.Equal(text.Score, hybrid.TextScore);
        Assert.False(hybrid.PhotoUsed);
        Assert.Null(hybrid.ImageScore);
        var explanation = await Read<MatchExplanation.Summary>("hybrid-match-explanation");
        Assert.Equal("matches_available", explanation.Code);
        Assert.False(explanation.PhotoComparisonUsed);
        Assert.Equal("below_threshold",
            (await Read<MatchExplanation.Summary>("hybrid-match-explanation?minScore=0.90")).Code);

        using (var forbidden = await fixture.GetReportViewAsync(lost.Id, "matches", finder.Id))
            Assert.Equal(HttpStatusCode.NotFound, forbidden.StatusCode);
        Assert.Equal(text, Assert.Single(await Read<MatchResponse[]>("matches")));

        // A still-active cached candidate may no longer be eligible after an identity edit.
        found.Title = "Logitech bilgisayar";
        await db.SaveChangesAsync(ct);
        Assert.Empty(await Read<MatchResponse[]>("matches"));
        Assert.Empty(await Read<HybridMatchResponse[]>("hybrid-matches"));
        Assert.Equal("no_category_candidates",
            (await Read<MatchExplanation.Summary>("hybrid-match-explanation")).Code);

        async Task<T> Read<T>(string view)
        {
            using var response = await fixture.GetReportViewAsync(lost.Id, view, requester.Id);
            response.EnsureSuccessStatusCode();
            var value = await response.Content.ReadFromJsonAsync<T>(ct);
            Assert.NotNull(value);
            return value!;
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string directory = Directory.CreateTempSubdirectory("p02-claims-").FullName;
        private readonly string schema = "claims_" + Guid.NewGuid().ToString("N");
        private readonly Guid owner = Guid.NewGuid();
        private readonly string? pgSocket = Environment.GetEnvironmentVariable("P02_TEST_POSTGRES_SOCKET");
        private readonly string? pgPort = Environment.GetEnvironmentVariable("P02_TEST_POSTGRES_TCP_PORT");
        private readonly string? pgPassword = Environment.GetEnvironmentVariable("P02_TEST_POSTGRES_TCP_PASSWORD");
        private readonly string? pgMarker = Environment.GetEnvironmentVariable("P02_TEST_POSTGRES_TCP_MARKER");
        private bool schemaCreated;
        private WriteBarrier? barrier;
        private WebApplication? app;
        private HttpClient? client;

        public bool IsPostgres => pgSocket is not null || pgPort is not null || pgPassword is not null || pgMarker is not null;
        public int BarrierArrivals => barrier?.Arrivals ?? 0;
        public IDistributedCache MatchStore => app!.Services.GetRequiredService<IDistributedCache>();
        public Guid First { get; private set; }
        public Guid Second { get; private set; }
        public Guid Third { get; private set; }
        public Guid Independent { get; private set; }

        private string PgConnection(bool schemaScoped)
        {
            if (pgPort is not null || pgPassword is not null || pgMarker is not null)
            {
                if (pgSocket is not null || !int.TryParse(pgPort, out int port) || port < 1024 ||
                    port > 65535 || port is 5432 or 5433 or 5434 ||
                    pgPassword is null || pgPassword.Length != 64 || !pgPassword.All(Uri.IsHexDigit) ||
                    pgMarker is null || pgMarker.Length != 64 || !pgMarker.All(Uri.IsHexDigit))
                    throw new InvalidOperationException("Invalid disposable PostgreSQL TCP test configuration.");
                return new NpgsqlConnectionStringBuilder
                {
                    Host = "127.0.0.1", Port = port, Database = "p02_synthetic", Username = "postgres",
                    Password = pgPassword, Pooling = false, SearchPath = schemaScoped ? schema : null,
                    Timeout = 5, CommandTimeout = 30
                }.ConnectionString;
            }
            if (pgSocket is null || Path.GetDirectoryName(pgSocket) != "/tmp" ||
                !Path.GetFileName(pgSocket).StartsWith("p02-pg.", StringComparison.Ordinal))
                throw new InvalidOperationException("Use a dedicated temporary P0.2 PostgreSQL Unix socket.");
            return new NpgsqlConnectionStringBuilder
            {
                Host = pgSocket, Database = "p02_synthetic", Username = "postgres",
                Pooling = false, SearchPath = schemaScoped ? schema : null
            }.ConnectionString;
        }

        public AppDbContext CreateContext(DbContextOptions<AppDbContext>? sqliteOptions = null)
        {
            if (IsPostgres)
            {
                var options = new DbContextOptionsBuilder<PostgresAppDbContext>().UseNpgsql(PgConnection(true));
                if (barrier is not null) options.AddInterceptors(barrier);
                return new PostgresAppDbContext(options.Options);
            }
            return new AppDbContext(sqliteOptions ?? new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(new SqliteConnectionStringBuilder
                {
                    DataSource = Path.Combine(directory, "claims.db"), Pooling = false
                }.ConnectionString).Options);
        }

        private async Task RunSchemaCommandAsync(string sql, CancellationToken ct)
        {
            await using var conn = new NpgsqlConnection(PgConnection(false));
            await conn.OpenAsync(ct);
            await using var command = new NpgsqlCommand(sql, conn);
            await command.ExecuteNonQueryAsync(ct);
        }

        private async Task VerifyTcpTargetAsync(CancellationToken ct)
        {
            if (pgPort is null && pgPassword is null && pgMarker is null) return;
            await using var conn = new NpgsqlConnection(PgConnection(false));
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand("""
                SELECT shobj_description(oid, 'pg_database') FROM pg_database
                WHERE datname = current_database() AND datname = 'p02_synthetic'
                """, conn);
            if (await cmd.ExecuteScalarAsync(ct) is not string marker || marker != pgMarker)
                throw new InvalidOperationException("Disposable PostgreSQL database marker mismatch; no schema created.");
        }

        public static async Task<Fixture> StartAsync(bool forceOverlap = false, bool previousMigration = false, bool thirdContender = false, bool forceReportOverlap = false, bool enableMatchCache = false)
        {
            var fixture = new Fixture();
            try
            {
                await fixture.InitializeAsync(forceOverlap, previousMigration, thirdContender, forceReportOverlap, enableMatchCache);
                return fixture;
            }
            catch
            {
                await fixture.DisposeAsync();
                throw;
            }
        }

        private async Task InitializeAsync(bool forceOverlap, bool previousMigration, bool thirdContender, bool forceReportOverlap, bool enableMatchCache)
        {
            var ct = TestContext.Current.CancellationToken;
            if (IsPostgres)
            {
                await VerifyTcpTargetAsync(ct);
                await RunSchemaCommandAsync($"CREATE SCHEMA {schema}", ct);
                schemaCreated = true;
            }
            await using (var db = CreateContext())
            {
                await db.Database.GetService<IMigrator>().MigrateAsync(
                    previousMigration ? OwnershipMigrationRange(db).Previous : null, ct);

                await using var historical = previousMigration
                    ? CreateHistoricalSeedContext(db) : null;

                var seedDb = historical ?? db;
                var reviewer = new AppUser { Id = owner, Email = "finder@example.test" };
                var found = new ItemReport { Owner = reviewer, ReportType = ReportType.Found };
                var otherFound = new ItemReport { Owner = reviewer, ReportType = ReportType.Found };

                OwnershipClaim Claim(int index, ItemReport item)
                {
                    var requester = new AppUser { Email = $"claimant{index}@example.test" };
                    return new()
                    {
                        Requester = requester,
                        LostReport = new ItemReport { Owner = requester, ReportType = ReportType.Lost },
                        FoundReport = item
                    };
                }

                var first = Claim(1, found);
                var second = Claim(2, found);
                var independent = Claim(3, otherFound);
                seedDb.AddRange(first, second, independent);
                if (thirdContender)
                {
                    var third = Claim(4, found);
                    seedDb.Add(third);
                    Third = third.Id;
                }
                await seedDb.SaveChangesAsync(ct);
                (First, Second, Independent) = (first.Id, second.Id, independent.Id);
            }

            if (previousMigration) return;
            if (IsPostgres && forceOverlap) barrier = new WriteBarrier(thirdContender ? 3 : 2);
            if (IsPostgres && forceReportOverlap) barrier = new WriteBarrier(2, "Reports");
            string socket = Path.Combine(directory, "api.sock");
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.ConfigureKestrel(kestrel => kestrel.ListenUnixSocket(socket));
            builder.Configuration["RabbitMq:Enabled"] = "false";
            builder.Configuration["Redis:Enabled"] = enableMatchCache ? "true" : "false";
            builder.Services.AddRateLimiter(options =>
            {
                options.AddPolicy("handover-issue", _ => RateLimitPartition.GetNoLimiter("issue"));
                options.AddPolicy("handover-redeem", _ => RateLimitPartition.GetNoLimiter("redeem"));
            });
            builder.Services.AddScoped(_ => CreateContext());
            builder.Services.AddAuthorization();
            builder.Services.AddSingleton<RabbitMqReportPublisher>();
            builder.Services.AddDistributedMemoryCache();
            builder.Services.AddSingleton<MatchCache>();
            builder.Services.AddSingleton<PhotoStorage>();
            builder.Configuration["PhotoStorage:Root"] = Path.Combine(directory, "photos");
            app = builder.Build();
            app.Use((context, next) =>
            {
                var actor = context.Request.Headers["Synthetic-Actor"].FirstOrDefault() ?? owner.ToString();
                context.User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim("sub", actor)], "synthetic"));
                return next(context);
            });
            app.UseRateLimiter();
            app.UseAuthorization();
            app.MapOwnershipClaimEndpoints();
            app.MapReportEndpoints();
            await app.StartAsync(ct);
            client = new HttpClient(new SocketsHttpHandler
            {
                ConnectCallback = async (_, token) =>
                {
                    var connection = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                    try
                    {
                        await connection.ConnectAsync(new UnixDomainSocketEndPoint(socket), token);
                        return new NetworkStream(connection, ownsSocket: true);
                    }
                    catch
                    {
                        connection.Dispose();
                        throw;
                    }
                }
            }) { BaseAddress = new Uri("http://localhost") };
        }

        public async Task<HttpResponseMessage> GetReportViewAsync(Guid id, string view, Guid actor)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/reports/{id}/{view}");
            request.Headers.Add("Synthetic-Actor", actor.ToString());
            return await client!.SendAsync(request, TestContext.Current.CancellationToken);
        }

        public async Task<HttpResponseMessage> EditIdentityAsync(ItemReport report, string title)
        {
            using var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/reports/{report.Id}/identity");
            request.Headers.Add("Synthetic-Actor", report.OwnerId.ToString());
            request.Content = JsonContent.Create(new UpdateReportIdentityRequest(title, report.Brand, report.Title, report.Brand));
            return await client!.SendAsync(request, TestContext.Current.CancellationToken);
        }

        public async Task<HttpResponseMessage> ChangeReportStatusAsync(Guid id, Guid actor, ReportStatus status)
        {
            using var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/reports/{id}/status");
            request.Headers.Add("Synthetic-Actor", actor.ToString());
            request.Content = JsonContent.Create(new { status = (int)status });
            return await client!.SendAsync(request, TestContext.Current.CancellationToken);
        }

        public async Task<HttpResponseMessage> CreateClaimAsync(Guid lost, Guid found, Guid actor)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/claims/");
            request.Headers.Add("Synthetic-Actor", actor.ToString());
            request.Content = JsonContent.Create(new CreateOwnershipClaimRequest(lost, found));
            return await client!.SendAsync(request, TestContext.Current.CancellationToken);
        }

        public Task<HttpResponseMessage> ReviewAsync(Guid id) => client!.PostAsJsonAsync(
            $"/api/v1/claims/{id}/review", new ReviewOwnershipClaimRequest(ClaimDecision.Approve, true),
            TestContext.Current.CancellationToken);

        public async Task DeliverAsync(OwnershipClaim claim)
        {
            var ct = TestContext.Current.CancellationToken;
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/claims/{claim.Id}/handover-code");
            request.Headers.Add("Synthetic-Actor", claim.RequesterId.ToString());
            using var issued = await client!.SendAsync(request, ct);
            Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
            var challenge = await issued.Content.ReadFromJsonAsync<JsonElement>(ct);
            using var delivered = await client.PostAsJsonAsync($"/api/v1/claims/{claim.Id}/deliver",
                new DeliverOwnershipClaimRequest(challenge.GetProperty("code").GetString(), true), ct);
            Assert.Equal(HttpStatusCode.OK, delivered.StatusCode);
        }

        public async ValueTask DisposeAsync()
        {
            client?.Dispose();
            if (app is not null)
            {
                await app.StopAsync();
                await app.DisposeAsync();
            }
            if (schemaCreated) await RunSchemaCommandAsync($"DROP SCHEMA IF EXISTS {schema} CASCADE", CancellationToken.None);
            Directory.Delete(directory, recursive: true);
        }
    }
}
