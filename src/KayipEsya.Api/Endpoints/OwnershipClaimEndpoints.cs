using System.Security.Claims;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Endpoints;

public enum ClaimDecision { Approve = 1, Reject = 2 }

public sealed record CreateOwnershipClaimRequest(Guid LostReportId, Guid FoundReportId);
public sealed record ReviewOwnershipClaimRequest(ClaimDecision Decision, bool OwnershipVerified = false);

// No e-mail, phone, password hash or other claimants' private report description is returned.
public sealed record OwnershipClaimResponse(
    Guid Id, Guid LostReportId, Guid FoundReportId,
    OwnershipClaimStatus Status, DateTime CreatedAtUtc,
    DateTime? ReviewedAtUtc, DateTime? DeliveredAtUtc)
{
    public static OwnershipClaimResponse From(OwnershipClaim c) => new(
        c.Id, c.LostReportId, c.FoundReportId,
        c.Status, c.CreatedAtUtc, c.ReviewedAtUtc, c.DeliveredAtUtc);
}

public static class OwnershipClaimEndpoints
{
    public static IEndpointRouteBuilder MapOwnershipClaimEndpoints(this IEndpointRouteBuilder app)
    {
        var claims = app.MapGroup("/api/v1/claims")
            .WithTags("Ownership Claims").RequireAuthorization();

        claims.MapPost("/", CreateAsync);
        claims.MapGet("/mine", MineAsync);
        claims.MapGet("/received", ReceivedAsync);
        claims.MapGet("/{id:guid}", GetAsync);
        claims.MapPost("/{id:guid}/review", ReviewAsync);
        claims.MapPost("/{id:guid}/cancel", CancelAsync);
        claims.MapPost("/{id:guid}/deliver", DeliverAsync);
        return app;
    }

    private static async Task<IResult> CreateAsync(
        CreateOwnershipClaimRequest request, ClaimsPrincipal principal,
        AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out var userId)) return Results.Unauthorized();
        if (request.LostReportId == Guid.Empty || request.FoundReportId == Guid.Empty ||
            request.LostReportId == request.FoundReportId)
            return Results.BadRequest(new { message = "Gecersiz bildirim kimlikleri." });

        var lost = await db.Reports.AsNoTracking().FirstOrDefaultAsync(
            r => r.Id == request.LostReportId && r.OwnerId == userId, ct);
        var found = await db.Reports.AsNoTracking().FirstOrDefaultAsync(
            r => r.Id == request.FoundReportId, ct);
        if (lost is null || found is null) return Results.NotFound();

        if (!OwnershipClaimRules.CanCreate(lost, found, userId))
            return Results.BadRequest(new { message = "Bu bildirim cifti icin talep olusturulamaz." });

        if (await db.OwnershipClaims.AnyAsync(c =>
                c.LostReportId == lost.Id && c.FoundReportId == found.Id, ct))
            return Results.Conflict(new { message = "Bu bildirim cifti icin talep zaten mevcut." });

        var claim = new OwnershipClaim
        {
            LostReportId = lost.Id,
            FoundReportId = found.Id,
            RequesterId = userId
        };
        db.OwnershipClaims.Add(claim);
        // The claim and its private notification are saved atomically.
        UserNotificationService.Queue(
            db, found.OwnerId, userId, UserNotificationKind.ClaimReceived,
            claim.Id, $"claim:{claim.Id:N}:created");
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is SqliteException { SqliteErrorCode: 19 })
        {
            return Results.Conflict(new { message = "Ayni talep zaten mevcut." });
        }
        return Results.Created($"/api/v1/claims/{claim.Id}", OwnershipClaimResponse.From(claim));
    }

    private static async Task<IResult> MineAsync(
        ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out var userId)) return Results.Unauthorized();
        var claims = await db.OwnershipClaims.AsNoTracking()
            .Where(c => c.RequesterId == userId)
            .OrderByDescending(c => c.CreatedAtUtc).Take(100).ToListAsync(ct);
        return Results.Ok(claims.Select(OwnershipClaimResponse.From));
    }

    private static async Task<IResult> ReceivedAsync(
        ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out var userId)) return Results.Unauthorized();
        var claims = await db.OwnershipClaims.AsNoTracking()
            .Where(c => c.FoundReport.OwnerId == userId)
            .OrderByDescending(c => c.CreatedAtUtc).Take(100).ToListAsync(ct);
        return Results.Ok(claims.Select(OwnershipClaimResponse.From));
    }

    private static async Task<IResult> GetAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out var userId)) return Results.Unauthorized();
        var claim = await db.OwnershipClaims.AsNoTracking().FirstOrDefaultAsync(
            c => c.Id == id &&
                 (c.RequesterId == userId || c.FoundReport.OwnerId == userId), ct);
        return claim is null ? Results.NotFound() : Results.Ok(OwnershipClaimResponse.From(claim));
    }

    private static async Task<IResult> ReviewAsync(
        Guid id, ReviewOwnershipClaimRequest request, ClaimsPrincipal principal,
        AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out var reviewerId)) return Results.Unauthorized();
        if (!Enum.IsDefined(request.Decision))
            return Results.BadRequest(new { message = "Gecersiz karar." });
        if (request.Decision == ClaimDecision.Approve && !request.OwnershipVerified)
            return Results.BadRequest(new { message = "Onaydan once manuel sahiplik dogrulamasi gerekir." });

        // SQLite serializes write transactions, limiting conflicting decisions.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var claim = await db.OwnershipClaims
            .Include(c => c.LostReport).Include(c => c.FoundReport)
            .FirstOrDefaultAsync(c => c.Id == id && c.FoundReport.OwnerId == reviewerId, ct);
        if (claim is null) return Results.NotFound();
        if (!OwnershipClaimRules.CanReview(claim, reviewerId))
            return Results.Conflict(new { message = "Talep bu durumda degerlendirilemez." });

        if (request.Decision == ClaimDecision.Approve &&
            await db.OwnershipClaims.AnyAsync(c => c.Id != id &&
                c.FoundReportId == claim.FoundReportId &&
                (c.Status == OwnershipClaimStatus.Approved ||
                 c.Status == OwnershipClaimStatus.Delivered), ct))
            return Results.Conflict(new { message = "Bu bulunan esya icin onayli bir talep var." });

        claim.Status = request.Decision == ClaimDecision.Approve
            ? OwnershipClaimStatus.Approved : OwnershipClaimStatus.Rejected;
        claim.ReviewerId = reviewerId;
        claim.ReviewedAtUtc = DateTime.UtcNow;
        UserNotificationService.Queue(
            db, claim.RequesterId, reviewerId,
            UserNotificationKind.ClaimReviewed, claim.Id,
            $"claim:{claim.Id:N}:reviewed");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(OwnershipClaimResponse.From(claim));
    }

    private static async Task<IResult> CancelAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out var userId))
            return Results.Unauthorized();

        // Avoid disclosing claims to unrelated users.
        bool exists = await db.OwnershipClaims.AsNoTracking()
            .AnyAsync(c =>
                c.Id == id && c.RequesterId == userId, ct);

        if (!exists)
            return Results.NotFound();

        // Single conditional SQL update. A concurrent status change
        // cannot be overwritten by a stale read.
        int changed = await db.OwnershipClaims
            .Where(c =>
                c.Id == id &&
                c.RequesterId == userId &&
                c.Status == OwnershipClaimStatus.Pending)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(
                    c => c.Status,
                    OwnershipClaimStatus.Cancelled), ct);

        if (changed != 1)
            return Results.Conflict(new
            {
                message = "Yalnizca bekleyen talep iptal edilebilir."
            });

        var cancelled = await db.OwnershipClaims.AsNoTracking()
            .FirstAsync(c =>
                c.Id == id && c.RequesterId == userId, ct);

        return Results.Ok(OwnershipClaimResponse.From(cancelled));
    }
    private static async Task<IResult> DeliverAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        RabbitMqReportPublisher events, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out var reviewerId)) return Results.Unauthorized();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var claim = await db.OwnershipClaims
            .Include(c => c.LostReport).Include(c => c.FoundReport)
            .FirstOrDefaultAsync(c => c.Id == id && c.FoundReport.OwnerId == reviewerId, ct);
        if (claim is null) return Results.NotFound();
        if (!OwnershipClaimRules.CanDeliver(claim, reviewerId))
            return Results.Conflict(new { message = "Teslim icin onayli ve aktif bir talep gerekir." });

        claim.Status = OwnershipClaimStatus.Delivered;
        claim.DeliveredAtUtc = DateTime.UtcNow;
        claim.LostReport.Status = ReportStatus.Resolved;
        claim.FoundReport.Status = ReportStatus.Resolved;
        UserNotificationService.Queue(
            db, claim.RequesterId, reviewerId,
            UserNotificationKind.ClaimDelivered, claim.Id,
            $"claim:{claim.Id:N}:delivered");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await events.PublishChangedAsync(claim.LostReportId, ct);
        await events.PublishChangedAsync(claim.FoundReportId, ct);
        return Results.Ok(OwnershipClaimResponse.From(claim));
    }
}
