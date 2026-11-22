using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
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

        var migrations = db.Database.GetMigrations().ToArray();
        string? script = manualScript ? db.GetService<IMigrator>().GenerateScript(
            migrations[^2], migrations[^1], fixture.IsPostgres ?
                MigrationsSqlGenerationOptions.Idempotent : MigrationsSqlGenerationOptions.Default) : null;
        Task ApplyAsync(AppDbContext context) => script is null
            ? context.Database.MigrateAsync(ct)
            : context.Database.ExecuteSqlRawAsync(script, ct);

        var failure = await Record.ExceptionAsync(() => ApplyAsync(db));
        Assert.NotNull(failure);
        Assert.Contains(fixture.IsPostgres ? "multiple Approved or Delivered claims" :
            "ResolveDuplicateWinningOwnershipClaimsBeforeMigration", failure.Message);

        await using var check = fixture.CreateContext();
        Assert.Single(await check.Database.GetPendingMigrationsAsync(ct));
        Assert.Equal(1, await check.OwnershipClaims.CountAsync(c => c.Status == OwnershipClaimStatus.Approved, ct));
        Assert.Equal(1, await check.OwnershipClaims.CountAsync(c => c.Status == OwnershipClaimStatus.Delivered, ct));
        Assert.Equal(3, await check.OwnershipClaims.CountAsync(ct));

        // Resolve only the synthetic conflict and apply the same migration again.
        await check.OwnershipClaims.Where(c => c.Id == fixture.Second)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.Status, OwnershipClaimStatus.Pending), ct);
        await ApplyAsync(check);
        Assert.Empty(await check.Database.GetPendingMigrationsAsync(ct));
        if (manualScript && fixture.IsPostgres) await ApplyAsync(check);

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
            var migrations = db.Database.GetMigrations().ToArray();
            var options = db.Database.IsNpgsql() ? MigrationsSqlGenerationOptions.Idempotent :
                MigrationsSqlGenerationOptions.Default;
            string sql = db.GetService<IMigrator>().GenerateScript(migrations[^2], migrations[^1], options);
            Assert.Contains("CREATE UNIQUE INDEX \"" + AppDbContext.UniqueWinningClaimIndex + "\"", sql);
            Assert.Contains("WHERE \"Status\" IN (1, 4)", sql);
            Assert.Contains("DROP INDEX", db.GetService<IMigrator>().GenerateScript(migrations[^1], migrations[^2]));
        }
    }

    private sealed class ReviewBarrier(int expectedArrivals) : DbCommandInterceptor
    {
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int arrivals;
        public int Arrivals => Volatile.Read(ref arrivals);

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("UPDATE \"OwnershipClaims\"", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref arrivals) == expectedArrivals) release.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }
            return result;
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string directory = Directory.CreateTempSubdirectory("p02-claims-").FullName;
        private readonly string schema = "claims_" + Guid.NewGuid().ToString("N");
        private readonly Guid owner = Guid.NewGuid();
        private readonly string? pgSocket = Environment.GetEnvironmentVariable("P02_TEST_POSTGRES_SOCKET");
        private bool schemaCreated;
        private ReviewBarrier? barrier;
        private WebApplication? app;
        private HttpClient? client;

        public bool IsPostgres => pgSocket is not null;
        public int BarrierArrivals => barrier?.Arrivals ?? 0;
        public Guid First { get; private set; }
        public Guid Second { get; private set; }
        public Guid Third { get; private set; }
        public Guid Independent { get; private set; }

        private string PgConnection(bool schemaScoped)
        {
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

        public static async Task<Fixture> StartAsync(bool forceOverlap = false, bool previousMigration = false, bool thirdContender = false)
        {
            var fixture = new Fixture();
            try
            {
                await fixture.InitializeAsync(forceOverlap, previousMigration, thirdContender);
                return fixture;
            }
            catch
            {
                await fixture.DisposeAsync();
                throw;
            }
        }

        private async Task InitializeAsync(bool forceOverlap, bool previousMigration, bool thirdContender)
        {
            var ct = TestContext.Current.CancellationToken;
            if (IsPostgres)
            {
                await RunSchemaCommandAsync($"CREATE SCHEMA {schema}", ct);
                schemaCreated = true;
            }
            await using (var db = CreateContext())
            {
                var migrations = db.Database.GetMigrations().ToArray();
                await db.Database.GetService<IMigrator>().MigrateAsync(previousMigration ? migrations[^2] : null, ct);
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
                db.AddRange(first, second, independent);
                if (thirdContender)
                {
                    var third = Claim(4, found);
                    db.Add(third);
                    Third = third.Id;
                }
                await db.SaveChangesAsync(ct);
                (First, Second, Independent) = (first.Id, second.Id, independent.Id);
            }

            if (previousMigration) return;
            if (IsPostgres && forceOverlap) barrier = new ReviewBarrier(thirdContender ? 3 : 2);
            string socket = Path.Combine(directory, "api.sock");
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.ConfigureKestrel(kestrel => kestrel.ListenUnixSocket(socket));
            builder.Configuration["RabbitMq:Enabled"] = "false";
            builder.Services.AddRateLimiter(options =>
            {
                options.AddPolicy("handover-issue", _ => RateLimitPartition.GetNoLimiter("issue"));
                options.AddPolicy("handover-redeem", _ => RateLimitPartition.GetNoLimiter("redeem"));
            });
            builder.Services.AddScoped(_ => CreateContext());
            builder.Services.AddAuthorization();
            builder.Services.AddSingleton<RabbitMqReportPublisher>();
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
