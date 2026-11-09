using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace KayipEsya.Api.Data;

/// <summary>
/// PostgreSQL migration context. SQLite migrations stay on AppDbContext.
/// The EF model is inherited; migrations are maintained independently per provider.
/// </summary>
public sealed class PostgresAppDbContext(DbContextOptions<PostgresAppDbContext> options)
    : AppDbContext(options)
{
}

/// <summary>
/// Creates the PostgreSQL context for "dotnet ef migrations add" without connecting
/// to a database. This placeholder connection string is never used at runtime.
/// </summary>
public sealed class PostgresAppDbContextFactory
    : IDesignTimeDbContextFactory<PostgresAppDbContext>
{
    public PostgresAppDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<PostgresAppDbContext>();
        builder.UseNpgsql("Host=localhost;Port=5434;Database=kayip_esya;Username=dev;Password=design_time_only");
        return new PostgresAppDbContext(builder.Options);
    }
}
