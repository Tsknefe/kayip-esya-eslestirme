using System.Security.Claims;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KayipEsya.Api.Endpoints;

public enum ClaimDecision { Approve = 1, Reject = 2 }

public sealed record CreateOwnershipClaimRequest(Guid LostReportId, Guid FoundReportId);
public sealed record ReviewOwnershipClaimRequest(ClaimDecision Decision, bool OwnershipVerified = false);
public sealed record DeliverOwnershipClaimRequest(string? Code, bool PhysicalHandoverConfirmed = false);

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
        claims.MapPost("/{id:guid}/handover-code", IssueHandoverCodeAsync)
            .RequireRateLimiting("handover-issue");
        claims.MapPost("/{id:guid}/deliver", DeliverAsync)
            .RequireRateLimiting("handover-redeem");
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

        // Authenticate ownership before taking any locks on another report.
        if (!await db.Reports.AsNoTracking().AnyAsync(
                r => r.Id == request.LostReportId && r.OwnerId == userId, ct))
            return Results.NotFound();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Same ordered write-lock protocol as report closure and delivery.
        // On PostgreSQL the lock is held until commit; on SQLite the transaction
        // serializes writers. The no-op updates are rolled back on rejection.
        foreach (var reportId in new[] { request.LostReportId, request.FoundReportId }.Order())
        {
            int locked = await db.Reports.Where(r => r.Id == reportId &&
                (reportId != request.LostReportId || r.OwnerId == userId))
                .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.Status, r => r.Status), ct);
            if (locked != 1) return Results.NotFound();
        }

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
        await tx.CommitAsync(ct);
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

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var claim = await db.OwnershipClaims.AsNoTracking()
            .Include(c => c.LostReport).Include(c => c.FoundReport)
            .FirstOrDefaultAsync(c => c.Id == id && c.FoundReport.OwnerId == reviewerId, ct);
        if (claim is null) return Results.NotFound();
        if (!OwnershipClaimRules.CanReview(claim, reviewerId))
            return Results.Conflict(new { message = "Talep bu durumda degerlendirilemez." });

        var status = request.Decision == ClaimDecision.Approve
            ? OwnershipClaimStatus.Approved : OwnershipClaimStatus.Rejected;
        // Microsoft.Data.Sqlite starts a non-deferred write transaction by default.
        // No other writer can create a winner between this lookup and our update.
        // The provider exposes the extended UNIQUE code, but not the violated index name.
        if (db.Database.IsSqlite() && status == OwnershipClaimStatus.Approved &&
            await db.OwnershipClaims.AnyAsync(c => c.FoundReportId == claim.FoundReportId &&
                (c.Status == OwnershipClaimStatus.Approved || c.Status == OwnershipClaimStatus.Delivered), ct))
            return Results.Conflict(new { message = "Bu bulunan esya icin onayli bir talep var." });

        var reviewedAt = DateTime.UtcNow;
        int changed;
        try
        {
            changed = await db.OwnershipClaims
                .Where(c => c.Id == id && c.Status == OwnershipClaimStatus.Pending &&
                    c.RequesterId != reviewerId &&
                    db.Reports.Any(r => r.Id == c.FoundReportId && r.OwnerId == reviewerId &&
                        r.Status == ReportStatus.Active && !r.IsHidden) &&
                    db.Reports.Any(r => r.Id == c.LostReportId &&
                        r.Status == ReportStatus.Active && !r.IsHidden))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(c => c.Status, status)
                    .SetProperty(c => c.ReviewerId, reviewerId)
                    .SetProperty(c => c.ReviewedAtUtc, reviewedAt), ct);
        }
        catch (PostgresException e) when (status == OwnershipClaimStatus.Approved &&
            e.SqlState == PostgresErrorCodes.UniqueViolation &&
            e.TableName == "OwnershipClaims" && e.ConstraintName == AppDbContext.UniqueWinningClaimIndex)
        {
            await tx.RollbackAsync(CancellationToken.None);
            return Results.Conflict(new { message = "Bu bulunan esya icin onayli bir talep var." });
        }
        if (changed != 1)
            return Results.Conflict(new { message = "Talep bu durumda degerlendirilemez." });

        UserNotificationService.Queue(
            db, claim.RequesterId, reviewerId,
            UserNotificationKind.ClaimReviewed, claim.Id,
            $"claim:{claim.Id:N}:reviewed");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        claim.Status = status;
        claim.ReviewerId = reviewerId;
        claim.ReviewedAtUtc = reviewedAt;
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
    // Lock the claim before reading the challenge or changing it. This uses
    // the same database write-lock protocol as ClaimMessageEndpoints.
    private static async Task<IResult> IssueHandoverCodeAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!CurrentUser.TryGetId(principal, out var requesterId))
            return Results.Unauthorized();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        int locked = await db.OwnershipClaims
            .Where(c => c.Id == id && c.RequesterId == requesterId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.Status, c => c.Status), ct);
        if (locked != 1) return Results.NotFound();

        var claim = await db.OwnershipClaims.AsNoTracking()
            .Include(c => c.LostReport).Include(c => c.FoundReport)
            .FirstAsync(c => c.Id == id, ct);
        if (claim.ReviewerId is not Guid reviewerId || reviewerId == requesterId ||
            !OwnershipClaimRules.CanDeliver(claim, reviewerId))
            return Results.Conflict(new { message = "Teslim kodu icin onayli ve aktif talep gerekir." });

        var challenge = await db.ClaimHandoverTokens
            .FirstOrDefaultAsync(x => x.OwnershipClaimId == id, ct);

        if (challenge?.ConsumedAtUtc is not null)
            return Results.Conflict(new { message = "Teslim kodu tuketilmis." });

        DateTime now = DateTime.UtcNow;
        // Persist a per-claim cooldown independent of the process rate limiter.
        if (challenge is not null && now < challenge.IssuedAtUtc.AddSeconds(5))
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);

        if (challenge is null)
        {
            challenge = new ClaimHandoverToken { OwnershipClaimId = id };
            db.ClaimHandoverTokens.Add(challenge);
        }

        string code = HandoverTokenCodec.Generate();
        challenge.CodeSha256 = HandoverTokenCodec.Hash(code);
        challenge.IssuedAtUtc = now;
        challenge.ExpiresAtUtc = now.AddMinutes(HandoverTokenCodec.MaxAgeMinutes);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        // Never put this code in a URL, event or persistent notification.
        return Results.Ok(new { code, expiresAtUtc = challenge.ExpiresAtUtc });
    }

    private static async Task<IResult> DeliverAsync(
        Guid id, DeliverOwnershipClaimRequest? request, ClaimsPrincipal principal, AppDbContext db,
        RabbitMqReportPublisher events, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out var reviewerId)) return Results.Unauthorized();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        int locked = await db.OwnershipClaims
            .Where(c => c.Id == id && c.FoundReport.OwnerId == reviewerId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.Status, c => c.Status), ct);
        if (locked != 1) return Results.NotFound();

        var claim = await db.OwnershipClaims.AsNoTracking()
            .Include(c => c.LostReport).Include(c => c.FoundReport)
            .FirstAsync(c => c.Id == id, ct);
        if (!OwnershipClaimRules.CanDeliver(claim, reviewerId) ||
            claim.RequesterId == reviewerId)
            return Results.Conflict(new { message = "Teslim icin onayli ve aktif bir talep gerekir." });

        if (request is null || !request.PhysicalHandoverConfirmed ||
            !HandoverTokenCodec.IsWellFormed(request.Code))
            return Results.BadRequest(new { message = "Teslim kodu ve fiziksel teslim dogrulamasi gerekir." });

        var challenge = await db.ClaimHandoverTokens
            .FirstOrDefaultAsync(x => x.OwnershipClaimId == id, ct);
        DateTime now = DateTime.UtcNow;
        if (challenge is null || challenge.ConsumedAtUtc is not null ||
            now < challenge.IssuedAtUtc || now >= challenge.ExpiresAtUtc ||
            !HandoverTokenCodec.Verify(request.Code, challenge.CodeSha256))
            return Results.Conflict(new { message = "Teslim kodu gecersiz, suresi dolmus veya kullanilmis." });

        // Conditional updates prevent a stale report snapshot from overwriting
        // cancellation, moderation or delivery by another claim. If either
        // report is no longer eligible, the transaction rolls back both.
        // Acquire report write locks in the same deterministic order as creation.
        // If the second report is ineligible, disposal rolls back the first update.
        foreach (var reportId in new[] { claim.LostReportId, claim.FoundReportId }.Order())
        {
            var expectedOwner = reportId == claim.LostReportId ? claim.RequesterId : reviewerId;
            int changed = await db.Reports
                .Where(r => r.Id == reportId && r.OwnerId == expectedOwner &&
                    r.Status == ReportStatus.Active && !r.IsHidden)
                .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.Status, ReportStatus.Resolved), ct);
            if (changed != 1)
                return Results.Conflict(new { message = "Teslim icin iki aktif ilan gerekir." });
        }

        now = DateTime.UtcNow;
        if (now < challenge.IssuedAtUtc || now >= challenge.ExpiresAtUtc)
            return Results.Conflict(new { message = "Teslim kodunun suresi dolmus." });

        int claimChanged = await db.OwnershipClaims
            .Where(c => c.Id == id && c.Status == OwnershipClaimStatus.Approved &&
                c.ReviewerId == reviewerId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(c => c.Status, OwnershipClaimStatus.Delivered)
                .SetProperty(c => c.DeliveredAtUtc, now), ct);
        if (claimChanged != 1)
            return Results.Conflict(new { message = "Talep durumu degismis." });

        challenge.ConsumedAtUtc = now;
        challenge.ConsumedById = reviewerId;
        UserNotificationService.Queue(
            db, claim.RequesterId, reviewerId,
            UserNotificationKind.ClaimDelivered, claim.Id,
            $"claim:{claim.Id:N}:delivered");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        claim.Status = OwnershipClaimStatus.Delivered;
        claim.DeliveredAtUtc = now;
        await events.PublishChangedAsync(claim.LostReportId, ct);
        await events.PublishChangedAsync(claim.FoundReportId, ct);
        return Results.Ok(OwnershipClaimResponse.From(claim));
    }
}
