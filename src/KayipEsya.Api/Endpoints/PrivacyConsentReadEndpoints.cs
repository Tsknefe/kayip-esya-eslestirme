using System.Security.Claims;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Endpoints;

public static class PrivacyConsentReadEndpoints
{
    public static IEndpointRouteBuilder MapPrivacyConsentReadEndpoints(this IEndpointRouteBuilder app, bool canRecord = false)
    {
        var group = app.MapGroup("/api/v1/privacy/consents")
            .RequireAuthorization()
            .RequireRateLimiting("privacy-consent-draft")
            .WithTags("Privacy Consent Draft");
        group.MapGet("/documents", DocumentsAsync);
        group.MapGet("/", StatesAsync);
        group.MapGet("/{purpose:int}/history", HistoryAsync);
        if (canRecord)
        {
            group.MapPost("/{purpose:int}/grant", GrantAsync);
            group.MapPost("/{purpose:int}/withdraw", WithdrawAsync);
        }
        return app;
    }

    private static bool CanRecord(HttpContext http)
    {
        var env = http.RequestServices.GetRequiredService<IHostEnvironment>();
        var config = http.RequestServices.GetRequiredService<IConfiguration>();
        return PrivacyConsentDraftCatalogue.IsWriteEnabled(env.EnvironmentName,
            config["PrivacyConsent:EnableDraftApi"], config["PrivacyConsent:EnableDraftWrites"]);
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
        return Results.Ok(new { isDraft = true, canRecord = CanRecord(http),
            documents = PrivacyConsentDraftCatalogue.Documents });
    }

    private static async Task<IResult> StatesAsync(ClaimsPrincipal principal, AppDbContext db,
        HttpContext http, CancellationToken ct)
    {
        var id = await ResolveUserAsync(principal, db, http, ct);
        if (id is null) return Results.Unauthorized();
        return Results.Ok(new { isDraft = true, canRecord = CanRecord(http),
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
        return Results.Ok(new { isDraft = true, canRecord = CanRecord(http),
            items = history.Items, nextBeforeRevision = history.NextBeforeRevision });
    }
    public sealed record GrantRequest(int? ExpectedRevision, string? DocumentVersion,
        string? DocumentSha256, bool? Confirmed);
    public sealed record WithdrawRequest(int? ExpectedRevision);

    private static async Task<IResult> GrantAsync(int purpose, GrantRequest request,
        ClaimsPrincipal principal, AppDbContext db, HttpContext http, TimeProvider clock,
        CancellationToken ct)
    {
        var id = await ResolveUserAsync(principal, db, http, ct);
        if (id is null) return Results.Unauthorized();
        if (!CanRecord(http)) return Results.NotFound();
        if (!Enum.IsDefined((PrivacyConsentPurpose)purpose) ||
            request.ExpectedRevision is null or < 0 || request.Confirmed != true ||
            string.IsNullOrEmpty(request.DocumentVersion) || string.IsNullOrEmpty(request.DocumentSha256))
            return Results.BadRequest(new { error = "Purpose, revision, document and explicit confirmation required." });
        var result = await PrivacyConsentWriteService.RecordAsync(db, id.Value,
            (PrivacyConsentPurpose)purpose, PrivacyConsentAction.Grant,
            request.ExpectedRevision.Value, request.DocumentVersion, request.DocumentSha256, clock, ct);
        return WriteResult(result);
    }

    private static async Task<IResult> WithdrawAsync(int purpose, WithdrawRequest request,
        ClaimsPrincipal principal, AppDbContext db, HttpContext http, TimeProvider clock,
        CancellationToken ct)
    {
        var id = await ResolveUserAsync(principal, db, http, ct);
        if (id is null) return Results.Unauthorized();
        if (!CanRecord(http)) return Results.NotFound();
        if (!Enum.IsDefined((PrivacyConsentPurpose)purpose) || request.ExpectedRevision is null or < 0)
            return Results.BadRequest(new { error = "Purpose and revision required." });
        var result = await PrivacyConsentWriteService.RecordAsync(db, id.Value,
            (PrivacyConsentPurpose)purpose, PrivacyConsentAction.Withdraw,
            request.ExpectedRevision.Value, null, null, clock, ct);
        return WriteResult(result);
    }

    private static IResult WriteResult(PrivacyConsentWriteService.Outcome result) =>
        result.Status switch
        {
            PrivacyConsentWriteService.ResultStatus.Conflict =>
                Results.Conflict(new { error = "Revision or document changed. Refresh before retrying." }),
            PrivacyConsentWriteService.ResultStatus.Busy =>
                Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
            _ => Results.Ok(new { isDraft = true, canRecord = true, changed = result.Changed,
                revision = result.Revision, lastAction = result.Action })
        };
}
