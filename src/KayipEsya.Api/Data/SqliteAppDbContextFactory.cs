using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace KayipEsya.Api.Data;

/// <summary>
/// Explicit SQLite design-time context.
/// Used only by EF Core tooling, not by the running API.
/// </summary>
public sealed class SqliteAppDbContextFactory
    : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;

        return new AppDbContext(options);
    }
}