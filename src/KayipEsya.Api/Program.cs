using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using KayipEsya.Api.Data;
using KayipEsya.Api.Endpoints;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

// Never commit a signing key. For local development use `dotnet user-secrets`.
string secret = builder.Configuration["Jwt:Secret"] ?? "";
if (Encoding.UTF8.GetByteCount(secret) < 32)
    throw new InvalidOperationException("Jwt:Secret en az 32 bayt olmali. README kurulumuna bakin.");

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// The existing SQLite database remains the default until PostgreSQL is explicitly enabled.
// PostgreSQL uses its own context/migration history, not the SQLite migrations.
string dbProvider = builder.Configuration["Database:Provider"] ?? "Sqlite";
if (dbProvider.Equals("Postgres", StringComparison.OrdinalIgnoreCase))
{
    string postgresConnection = builder.Configuration.GetConnectionString("Postgres") ?? "";
    if (string.IsNullOrWhiteSpace(postgresConnection))
        throw new InvalidOperationException(
            "PostgreSQL requires ConnectionStrings:Postgres (user-secrets or environment).");

    builder.Services.AddDbContext<PostgresAppDbContext>(
        options => options.UseNpgsql(postgresConnection));
    builder.Services.AddScoped<AppDbContext>(
        sp => sp.GetRequiredService<PostgresAppDbContext>());
}
else if (dbProvider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
{
    var sqlite = new SqliteConnectionStringBuilder(
        builder.Configuration.GetConnectionString("Default") ?? "Data Source=data/kayip_esya.db");
    if (!Path.IsPathRooted(sqlite.DataSource))
        sqlite.DataSource = Path.GetFullPath(
            Path.Combine(builder.Environment.ContentRootPath, sqlite.DataSource));
    Directory.CreateDirectory(Path.GetDirectoryName(sqlite.DataSource)!);
    builder.Services.AddDbContext<AppDbContext>(
        options => options.UseSqlite(sqlite.ToString()));
}
else
{
    throw new InvalidOperationException("Unknown Database:Provider. Use Sqlite or Postgres.");
}
// Redis is opt-in; local memory cache is the safe default for isolated tests.
// MatchCache tolerates Redis outages and queries the database instead.
if (builder.Configuration.GetValue<bool>("Redis:Enabled"))
{
    var redisConnection = builder.Configuration["Redis:ConnectionString"];
    if (string.IsNullOrWhiteSpace(redisConnection))
        throw new InvalidOperationException("Redis:ConnectionString must be set when Redis:Enabled=true.");
    builder.Services.AddStackExchangeRedisCache(options =>
    {
        options.Configuration = redisConnection;
        options.InstanceName = "kayipesya:dev:";
    });
}
else
{
    builder.Services.AddDistributedMemoryCache();
}
builder.Services.AddScoped<MatchCache>();
// Private filesystem storage is intentionally outside wwwroot.
builder.Services.AddSingleton<PhotoStorage>();
builder.Services.AddHttpClient<LocalAiService>(client =>
{
    client.Timeout = TimeSpan.FromMinutes(3);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    // Never follow a redirect from the explicitly loopback-only model server.
    AllowAutoRedirect = false
});
builder.Services.AddHttpClient(nameof(ElasticsearchReportIndex));
builder.Services.AddScoped<ElasticsearchReportIndex>();
builder.Services.AddSingleton<RabbitMqReportPublisher>();
builder.Services.AddHostedService<RabbitMqIndexWorker>();

builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1)
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("local-ai", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.User.FindFirst("sub")?.Value ??
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 4,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    options.AddPolicy("moderation", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.User.FindFirst("sub")?.Value ??
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 3,
                Window = TimeSpan.FromMinutes(10),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});
// Opt-in OpenTelemetry; disabled by default until collector is running.
builder.AddApiTelemetry();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Kayıp Eşya Eşleştirme API", Version = "v1"
    });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "JWT erişim anahtarı. Token'ı Bearer öneki olmadan girin.",
        Name = "Authorization", In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT"
    });
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    // Yerel gelistirme ortaminda EF Core Migrations kullan.
    using var scope = app.Services.CreateScope();
    if (dbProvider.Equals("Postgres", StringComparison.OrdinalIgnoreCase))
    {
        var pg = scope.ServiceProvider.GetRequiredService<PostgresAppDbContext>();
        if (!pg.Database.GetMigrations().Any())
            throw new InvalidOperationException(
                "PostgreSQL migrations are missing. Create the initial PostgreSQL migration first.");
        await pg.Database.MigrateAsync();
    }
    else
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
    }

    app.UseSwagger();

    app.UseSwaggerUI(options =>
    {
        options.RoutePrefix = "docs";
        options.SwaggerEndpoint(
            "/swagger/v1/swagger.json",
            "KayipEsya.Api v1"
        );
    });
}

app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "kayip-esya-api" }))
    .WithTags("System");
app.MapAuthEndpoints();
app.MapReportEndpoints();
app.MapOwnershipClaimEndpoints();
app.MapSearchEndpoints();
app.MapPhotoEndpoints();
app.MapAssistantEndpoints();
app.MapAdminEndpoints();
app.MapModerationEndpoints();
app.Run();
