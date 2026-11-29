using System.IdentityModel.Tokens.Jwt;
using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Npgsql;
using KayipEsya.Api.Contracts;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Endpoints;

public static class AuthEndpoints
{
    private static readonly AppUser DummyUser = new();
    private static readonly string DummyPasswordHash = new PasswordHasher<AppUser>()
        .HashPassword(DummyUser, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/v1/auth").WithTags("Authentication");
        auth.MapPost("/register", RegisterAsync)
            .WithMetadata(new AuthAbuseProtection.IpQuotaMarker(AuthAbuseProtection.IpQuota.Register));
        auth.MapPost("/token", LoginAsync)
            .WithMetadata(new AuthAbuseProtection.IpQuotaMarker(AuthAbuseProtection.IpQuota.Login));
        auth.MapPost("/student-token", StudentLoginAsync)
            .WithMetadata(new AuthAbuseProtection.IpQuotaMarker(AuthAbuseProtection.IpQuota.Login));
        auth.MapStudentRegistrationEndpoints();
        auth.MapGet("/me", MeAsync).RequireAuthorization();
        return app;
    }

    // The public response must not reveal whether the email exists.
    private static IResult RegistrationReceived() => Results.Json(
        new { message = "Kayit isteginiz alindi. Hesabiniz varsa mevcut sifrenizle giris yapabilirsiniz." },
        statusCode: StatusCodes.Status202Accepted);

    private static async Task<IResult> RegisterAsync(
        RegisterRequest request, AppDbContext db, IPasswordHasher<AppUser> hasher,
        IWebHostEnvironment environment, IConfiguration configuration,
        CancellationToken ct)
    {
        if (!StudentRegistrationEndpoints.DraftRegistrationEnabled(environment, configuration))
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

        if (StudentRegistrationEndpoints.ValidateLegalEvidence(
            request.PrivacyAcknowledged, request.TermsAccepted,
            request.PrivacyNoticeVersion, request.PrivacyNoticeSha256,
            request.TermsVersion, request.TermsSha256) is { } evidenceError)
            return evidenceError;

        string email = (request.Email ?? "").Trim().ToLowerInvariant();
        string name = (request.DisplayName ?? "").Trim();
        if (!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email || email.Length > 254)
            return Results.BadRequest(new { message = "Gecerli bir e-posta girin." });
        if (name.Length is < 2 or > 80 || request.Password is null || request.Password.Length is < 8 or > 128)
            return Results.BadRequest(new { message = "Ad 2-80, sifre 8-128 karakter olmali." });

        // Do comparable password-hashing work for both new and existing emails.
        // This does not replace email ownership verification before a live pilot.
        var user = new AppUser { Email = email, DisplayName = name };
        user.PasswordHash = hasher.HashPassword(user, request.Password);
        if (await db.Users.AsNoTracking().AnyAsync(u => u.Email == email, ct))
            return RegistrationReceived();

        db.Users.Add(user);
        db.RegistrationLegalAcceptances.Add(
            StudentRegistrationEndpoints.CreateAcceptance(user.Id, DateTime.UtcNow));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: "IX_Users_Email"
            } ||
            (ex.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 } sqlite &&
             sqlite.Message.Contains("Users.Email")))
        {
            // Concurrent duplicate email; do not hide unrelated database errors.
            return RegistrationReceived();
        }
        return RegistrationReceived();
    }

    private static Task<IResult> LoginAsync(
        LoginRequest request, AppDbContext db, IPasswordHasher<AppUser> hasher,
        JwtTokenService tokens, AuthAbuseProtection protection, HttpContext context,
        CancellationToken ct)
        => LoginCoreAsync(request.Email, request.Password, false,
            db, hasher, tokens, protection, context, ct);

    private static Task<IResult> StudentLoginAsync(
        StudentLoginRequest request, AppDbContext db, IPasswordHasher<AppUser> hasher,
        JwtTokenService tokens, AuthAbuseProtection protection, HttpContext context,
        CancellationToken ct)
        => LoginCoreAsync(request.StudentNumber, request.Password, true,
            db, hasher, tokens, protection, context, ct);

    private static async Task<IResult> LoginCoreAsync(
        string? input, string? password, bool studentLogin,
        AppDbContext db, IPasswordHasher<AppUser> hasher,
        JwtTokenService tokens, AuthAbuseProtection protection, HttpContext context,
        CancellationToken ct)
    {
        string identifier = (input ?? "").Trim().ToLowerInvariant();

        if (studentLogin)
        {
            if (identifier.Length is < 1 or > 32 ||
                identifier.Any(c => c is < '0' or > '9'))
                identifier = "";
        }
        else if (identifier.Length > 254)
        {
            identifier = "";
        }

        string attemptKey = (studentLogin ? "student:" : "email:") + identifier;

        using var attempt = protection.TryBegin(context.Connection.RemoteIpAddress, attemptKey,
            out var retryAfter, out bool capacityReached);
        if (attempt is null && !capacityReached)
        {
            AuthAbuseProtection.SetRetryAfter(context, retryAfter);
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        if (capacityReached &&
            protection.CheckOverflowQuota(context.Connection.RemoteIpAddress) is { } overflowRetry)
        {
            AuthAbuseProtection.SetRetryAfter(context, overflowRetry);
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        var user = identifier.Length == 0 ? null :
            studentLogin
                ? await db.Users.SingleOrDefaultAsync(u => u.StudentNumber == identifier, ct)
                : await db.Users.SingleOrDefaultAsync(
                    u => u.Email == identifier && u.StudentNumber == null, ct);
        // Perform comparable password hashing for unknown accounts as well.
        var verification = hasher.VerifyHashedPassword(user ?? DummyUser,
            user?.PasswordHash ?? DummyPasswordHash, password ?? "");
        if (user is null || password is null || verification == PasswordVerificationResult.Failed)
        {
            // The IP quota still bounds verification when the account table is full.
            // Existing account windows stay intact. Untracked failures are rejected.
            if (capacityReached)
            {
                AuthAbuseProtection.SetRetryAfter(context, retryAfter);
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }

            attempt?.Fail();
            return Results.Unauthorized();
        }

        var token = tokens.Create(user);
        attempt?.Succeed();
        return Results.Ok(new TokenResponse(token));
    }

    private static async Task<IResult> MeAsync(
        ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid id)) return Results.Unauthorized();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        return user is null ? Results.Unauthorized() :
            Results.Ok(new UserMeResponse(user.Id, user.DisplayName, user.Email)
            { IsStudent = user.StudentNumber != null });
    }
}

public static class CurrentUser
{
    public static bool TryGetId(ClaimsPrincipal principal, out Guid id) =>
        Guid.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out id);
}
