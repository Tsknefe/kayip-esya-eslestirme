using System.IdentityModel.Tokens.Jwt;
using System.Net.Mail;
using System.Security.Claims;
using KayipEsya.Api.Contracts;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/v1/auth").WithTags("Authentication");
        auth.MapPost("/register", RegisterAsync);
        auth.MapPost("/token", LoginAsync);
        auth.MapGet("/me", MeAsync).RequireAuthorization();
        return app;
    }

    private static async Task<IResult> RegisterAsync(
        RegisterRequest request, AppDbContext db, IPasswordHasher<AppUser> hasher,
        CancellationToken ct)
    {
        string email = (request.Email ?? "").Trim().ToLowerInvariant();
        string name = (request.DisplayName ?? "").Trim();
        if (!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email || email.Length > 254)
            return Results.BadRequest(new { message = "Gecerli bir e-posta girin." });
        if (name.Length is < 2 or > 80 || request.Password is null || request.Password.Length is < 8 or > 128)
            return Results.BadRequest(new { message = "Ad 2-80, sifre 8-128 karakter olmali." });
        if (await db.Users.AnyAsync(u => u.Email == email, ct))
            return Results.Conflict(new { message = "Bu e-posta zaten kayitli." });

        var user = new AppUser { Email = email, DisplayName = name };
        user.PasswordHash = hasher.HashPassword(user, request.Password);
        db.Users.Add(user);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return Results.Conflict(new { message = "Kayit yapilamadi." }); }
        return Results.Created($"/api/v1/auth/me", new UserResponse(user.Id, user.DisplayName));
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request, AppDbContext db, IPasswordHasher<AppUser> hasher,
        JwtTokenService tokens, CancellationToken ct)
    {
        string email = (request.Email ?? "").Trim().ToLowerInvariant();
        var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email, ct);
        if (user is null || request.Password is null ||
            hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password)
                == PasswordVerificationResult.Failed)
            return Results.Unauthorized();
        return Results.Ok(new TokenResponse(tokens.Create(user)));
    }

    private static async Task<IResult> MeAsync(
        ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid id)) return Results.Unauthorized();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        return user is null ? Results.Unauthorized() :
            Results.Ok(new UserMeResponse(user.Id, user.DisplayName, user.Email));
    }
}

public static class CurrentUser
{
    public static bool TryGetId(ClaimsPrincipal principal, out Guid id) =>
        Guid.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out id);
}
