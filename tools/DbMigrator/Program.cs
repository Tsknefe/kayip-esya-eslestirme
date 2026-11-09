using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: dotnet run --project tools/DbMigrator -- <sqlite-db-path>");
    return 2;
}

var sourcePath = Path.GetFullPath(args[0]);
var pgConnection = Environment.GetEnvironmentVariable("KAYIPESYA_POSTGRES");
if (!File.Exists(sourcePath))
{
    Console.Error.WriteLine("SQLite file not found. Nothing changed.");
    return 2;
}
if (string.IsNullOrWhiteSpace(pgConnection))
{
    Console.Error.WriteLine("KAYIPESYA_POSTGRES environment variable missing. Nothing changed.");
    return 2;
}

var sqliteConnection = new SqliteConnectionStringBuilder
{
    DataSource = sourcePath,
    Mode = SqliteOpenMode.ReadOnly
}.ToString();

await using var sqlite = new SqliteConnection(sqliteConnection);
await sqlite.OpenAsync();
using (var integrity = sqlite.CreateCommand())
{
    integrity.CommandText = "PRAGMA integrity_check;";
    if (!string.Equals((string?)await integrity.ExecuteScalarAsync(), "ok", StringComparison.Ordinal))
        throw new InvalidOperationException("SQLite integrity check failed.");
}
using (var foreignKey = sqlite.CreateCommand())
{
    foreignKey.CommandText = "PRAGMA foreign_key_check;";
    await using var reader = await foreignKey.ExecuteReaderAsync();
    if (await reader.ReadAsync())
        throw new InvalidOperationException("Source SQLite foreign key violation detected.");
}

var sqliteOptions = new DbContextOptionsBuilder<AppDbContext>()
    .UseSqlite(sqliteConnection).Options;
var postgresOptions = new DbContextOptionsBuilder<PostgresAppDbContext>()
    .UseNpgsql(pgConnection).Options;

await using var source = new AppDbContext(sqliteOptions);
await using var target = new PostgresAppDbContext(postgresOptions);

if (!await target.Database.CanConnectAsync())
    throw new InvalidOperationException("Cannot connect to target PostgreSQL database.");

var pending = (await target.Database.GetPendingMigrationsAsync()).ToArray();
if (pending.Length > 0)
    throw new InvalidOperationException(
        "Target PostgreSQL schema not ready. Pending migration(s): " +
        string.Join(", ", pending));

var existingUsers = await target.Users.CountAsync();
var existingReports = await target.Reports.CountAsync();
var existingClaims = await target.OwnershipClaims.CountAsync();
if (existingUsers != 0 || existingReports != 0 || existingClaims != 0)
    throw new InvalidOperationException(
        $"Target is NOT empty (users={existingUsers}, reports={existingReports}, claims={existingClaims}). " +
        "Import refused; no changes made.");

var users = await source.Users.AsNoTracking().ToListAsync();
var reports = await source.Reports.AsNoTracking().ToListAsync();
var claims = await source.OwnershipClaims.AsNoTracking().ToListAsync();

static DateTime Utc(DateTime input) => DateTime.SpecifyKind(input, DateTimeKind.Utc);
static DateTime? UtcOptional(DateTime? input) =>
    input.HasValue ? DateTime.SpecifyKind(input.Value, DateTimeKind.Utc) : null;

var importedUsers = users.Select(u => new AppUser
{
    Id = u.Id,
    Email = u.Email,
    DisplayName = u.DisplayName,
    PasswordHash = u.PasswordHash,
    CreatedAtUtc = Utc(u.CreatedAtUtc)
}).ToList();

var importedReports = reports.Select(r => new ItemReport
{
    Id = r.Id,
    OwnerId = r.OwnerId,
    ReportType = r.ReportType,
    Status = r.Status,
    Category = r.Category,
    Title = r.Title,
    Description = r.Description,
    Color = r.Color,
    Brand = r.Brand,
    LocationText = r.LocationText,
    OccurredAtUtc = Utc(r.OccurredAtUtc),
    CreatedAtUtc = Utc(r.CreatedAtUtc)
}).ToList();

var importedClaims = claims.Select(c => new OwnershipClaim
{
    Id = c.Id,
    LostReportId = c.LostReportId,
    FoundReportId = c.FoundReportId,
    RequesterId = c.RequesterId,
    ReviewerId = c.ReviewerId,
    Status = c.Status,
    CreatedAtUtc = Utc(c.CreatedAtUtc),
    ReviewedAtUtc = UtcOptional(c.ReviewedAtUtc),
    DeliveredAtUtc = UtcOptional(c.DeliveredAtUtc)
}).ToList();

Console.WriteLine(
    $"Source: users={users.Count}, reports={reports.Count}, claims={claims.Count}");
Console.WriteLine("PostgreSQL target is empty and migrations are current.");

await using var transaction = await target.Database.BeginTransactionAsync();
try
{
    target.Users.AddRange(importedUsers);
    await target.SaveChangesAsync();

    target.Reports.AddRange(importedReports);
    await target.SaveChangesAsync();

    target.OwnershipClaims.AddRange(importedClaims);
    await target.SaveChangesAsync();

    var userCount = await target.Users.CountAsync();
    var reportCount = await target.Reports.CountAsync();
    var claimCount = await target.OwnershipClaims.CountAsync();
    if (userCount != users.Count || reportCount != reports.Count || claimCount != claims.Count)
        throw new InvalidOperationException("Record counts do not match.");

    var userIds = importedUsers.Select(u => u.Id).ToHashSet();
    var reportIds = importedReports.Select(r => r.Id).ToHashSet();
    if (importedReports.Any(r => !userIds.Contains(r.OwnerId)) ||
        importedClaims.Any(c =>
            !reportIds.Contains(c.LostReportId) ||
            !reportIds.Contains(c.FoundReportId) ||
            !userIds.Contains(c.RequesterId) ||
            (c.ReviewerId.HasValue && !userIds.Contains(c.ReviewerId.Value))))
        throw new InvalidOperationException("Imported references did not validate.");

    await transaction.CommitAsync();
    Console.WriteLine("SUCCESS: SQLite -> PostgreSQL transfer complete.");
    Console.WriteLine(
        $"Verified: users={userCount}, reports={reportCount}, claims={claimCount}");
    return 0;
}
catch
{
    await transaction.RollbackAsync();
    Console.Error.WriteLine("Transfer failed; PostgreSQL transaction rolled back.");
    throw;
}
