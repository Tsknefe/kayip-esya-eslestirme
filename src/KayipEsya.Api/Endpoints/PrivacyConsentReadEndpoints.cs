using System.Security.Claims;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Endpoints;

public static class PrivacyConsentReadEndpoints
{
    public static IEndpointRouteBuilder MapPrivacyConsentReadEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/privacy/consents")
            .RequireAuthorization()
            .RequireRateLimiting("privacy-consent-draft")
            .WithTags("Privacy Consent Draft");
        group.MapGet("/documents", DocumentsAsync);
        group.MapGet("/", StatesAsync);
        group.MapGet("/{purpose:int}/history", HistoryAsync);
        return app;
    }

    private static async Task<Guid?> ResolveUserAsync(ClaimsPrincipal principal,
        AppDbContext db, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers["Cache-Control"] = "no-store";
        if (!CurrentUser.TryGetId(principal, out Guid id))
            return null;
        return await db.Users.AsNoTracking().AnyAsync(x => x.Id == id, ct) ? id : null;
    }

    private static async Task<IResult> DocumentsAsync(ClaimsPrincipal principal, AppDbContext db,
        HttpContext http, CancellationToken ct)
    {
        if (await ResolveUserAsync(principal, db, http, ct) is null)
            return Results.Unauthorized();
        return Results.Ok(new { isDraft = true, canRecord = false,
            documents = PrivacyConsentDraftCatalogue.Documents });
    }

    private static async Task<IResult> StatesAsync(ClaimsPrincipal principal, AppDbContext db,
        HttpContext http, CancellationToken ct)
    {
        var id = await ResolveUserAsync(principal, db, http, ct);
        if (id is null) return Results.Unauthorized();
        return Results.Ok(new { isDraft = true, canRecord = false,
            states = await PrivacyConsentReadService.ReadStatesAsync(db, id.Value, ct) });
    }

    private static async Task<IResult> HistoryAsync(int purpose, int? beforeRevision,
        ClaimsPrincipal principal, AppDbContext db, HttpContext http, CancellationToken ct)
    {
        var id = await ResolveUserAsync(principal, db, http, ct);
        if (id is null) return Results.Unauthorized();
        if (!Enum.IsDefined((PrivacyConsentPurpose)purpose) || beforeRevision is <= 0)
            return Results.BadRequest(new { error = "Invalid purpose or cursor." });
        var history = await PrivacyConsentReadService.ReadHistoryAsync(db, id.Value,
            (PrivacyConsentPurpose)purpose, beforeRevision, ct);
        return Results.Ok(new { isDraft = true, canRecord = false,
            items = history.Items, nextBeforeRevision = history.NextBeforeRevision });
    }
}
