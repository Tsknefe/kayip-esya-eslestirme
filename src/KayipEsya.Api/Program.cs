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
builder.Services.AddSingleton<PhotoShareService>();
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
// Browser UI integration is opt-in: no wildcards, implicit origins or cookies.
// Set Cors:AllowedOrigins:0 to the exact development frontend origin.
string[] allowedFrontendOrigins = builder.Configuration
    .GetSection("Cors:AllowedOrigins").GetChildren()
    .Select(child => child.Value)
    .Where(value => !string.IsNullOrWhiteSpace(value))
    .Select(value => value!.Trim())
    .Distinct(StringComparer.OrdinalIgnoreCase)
    .ToArray();
foreach (var origin in allowedFrontendOrigins)
{
    if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
        (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
        uri.UserInfo.Length != 0 || uri.AbsolutePath != "/" ||
        uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
        !string.Equals(origin, uri.GetLeftPart(UriPartial.Authority),
            StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException(
            "Cors:AllowedOrigins entries must be exact HTTP(S) origins, without wildcards, paths or credentials.");
}
if (allowedFrontendOrigins.Length != 0)
{
    builder.Services.AddCors(options => options.AddPolicy("configured-frontend", policy =>
        policy.WithOrigins(allowedFrontendOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()));
}

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<AuthAbuseProtection>();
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
    // Deterministic category previews have a separate bounded quota and do
    // not exhaust the GPU-heavy local vision/AI request allowance.
    options.AddPolicy("category-suggestion", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.User.FindFirst("sub")?.Value ??
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 8,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    // Focused brand checks use the same bounded inference semaphore as other
    // Ollama calls, but have a separate small request budget.
    options.AddPolicy("photo-brand", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.User.FindFirst("sub")?.Value ??
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 2,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    // Photo preparation/publication has its own bounded allowance so it does
    // not consume the separate local-AI assistant / recognition quota.
    options.AddPolicy("photo-share", context =>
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
    // Per-authenticated-user rate limiting for pickup conversation creation and messages.
    options.AddPolicy("pickup-chat", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.User.FindFirst("sub")?.Value ??
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 12,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    options.AddPolicy("claim-messages", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.User.FindFirst("sub")?.Value ??
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 12,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    options.AddPolicy("privacy-consent-draft", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ??
                context.User.FindFirst("sub")?.Value ??
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    options.AddPolicy("notification-center", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.User.FindFirst("sub")?.Value ??
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    options.AddPolicy("handover-issue", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ??
                context.User.FindFirst("sub")?.Value ??
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 6,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    options.AddPolicy("handover-redeem", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ??
                context.User.FindFirst("sub")?.Value ??
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 12,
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

// PostgreSQL requires an explicit migration step in every environment.
// Production never applies migrations on API startup; Development only does
// so after a dedicated opt-in, intended for disposable integration databases.
if (dbProvider.Equals("Postgres", StringComparison.OrdinalIgnoreCase))
{
    using var pgScope = app.Services.CreateScope();
    var pg = pgScope.ServiceProvider.GetRequiredService<PostgresAppDbContext>();
    var known = pg.Database.GetMigrations().ToArray();
    if (known.Length == 0)
        throw new InvalidOperationException("PostgreSQL migration chain was not registered.");

    bool explicitlyApply = app.Configuration.GetValue<bool>(
        "Database:ApplyPostgresMigrationsOnStartup");
    if (explicitlyApply && !app.Environment.IsDevelopment())
        throw new InvalidOperationException(
            "PostgreSQL startup migration is not permitted outside Development.");

    if (explicitlyApply)
    {
        await pg.Database.MigrateAsync();
    }
    else
    {
        var pending = (await pg.Database.GetPendingMigrationsAsync()).ToArray();
        if (pending.Length != 0)
            throw new InvalidOperationException(
                "PostgreSQL schema has pending migrations: " +
                string.Join(", ", pending) +
                ". No changes were applied. Back up and inspect the SQL first. " +
                "PostgreSQL migrations on API startup are disabled by default.");
    }
}

if (app.Environment.IsDevelopment())
{
    // SQLite retains existing local-development behavior. PostgreSQL is never
    // silently migrated via this development-only block.
    if (dbProvider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
    {
        using var sqliteScope = app.Services.CreateScope();
        var db = sqliteScope.ServiceProvider.GetRequiredService<AppDbContext>();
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

if (allowedFrontendOrigins.Length != 0)
    app.UseCors("configured-frontend");
app.UseAuthentication();
app.UseRateLimiter();
app.Use(AuthAbuseProtection.ApplyIpQuotaAsync);
app.UseAuthorization();
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "kayip-esya-api" }))
    .WithTags("System");
app.MapAuthEndpoints();
app.MapReportEndpoints();
app.MapOwnershipClaimEndpoints();
app.MapClaimMessageEndpoints();
app.MapUserNotificationEndpoints();
if (PrivacyConsentDraftCatalogue.IsEnabled(app.Environment.EnvironmentName,
    app.Configuration["PrivacyConsent:EnableDraftApi"]))
    app.MapPrivacyConsentReadEndpoints(PrivacyConsentDraftCatalogue.IsWriteEnabled(
        app.Environment.EnvironmentName, app.Configuration["PrivacyConsent:EnableDraftApi"],
        app.Configuration["PrivacyConsent:EnableDraftWrites"]));
app.MapSearchEndpoints();
app.MapPhotoEndpoints();
app.MapAssistantEndpoints();
app.MapPickupLocationEndpoints();
app.MapPickupConversationEndpoints();
app.MapAdminEndpoints();
app.MapModerationEndpoints();
app.Run();
