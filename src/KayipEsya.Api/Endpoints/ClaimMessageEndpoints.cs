using System.Security.Claims;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Endpoints;

// No recipient identity, email, phone, password hash, report description,
// private attachment or administrative data is returned by this endpoint.
public sealed record SendClaimMessageRequest(string? Body, bool PrivacyReviewed);
public sealed record ClaimMessageResponse(
    Guid Id, Guid OwnershipClaimId, string SenderRole, string Body,
    DateTime CreatedAtUtc)
{
    public static ClaimMessageResponse From(ClaimMessage m, Guid requesterId) =>
        new(m.Id, m.OwnershipClaimId,
            m.SenderId == requesterId ? "requester" : "finder",
            m.Body, m.CreatedAtUtc);
}

/// <summary>
/// Non-realtime, text-only conversations scoped to an existing verified-access
/// ownership claim. This channel cannot approve or deliver an item.
/// </summary>
public static class ClaimMessageEndpoints
{
    private const int MaxBodyLength = 500;
    private const int MaxMessagesPerClaim = 100;

    public static IEndpointRouteBuilder MapClaimMessageEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/claims/{id:guid}/messages")
            .RequireAuthorization().WithTags("Private Claim Messages");
        group.MapGet("/", ListAsync);
        group.MapPost("/", SendAsync).RequireRateLimiting("claim-messages");
        return app;
    }

    private static async Task<IResult> ListAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();

        // A single SQL statement reads authorization state and messages
        // from one consistent database snapshot.
        var conversation = await db.OwnershipClaims.AsNoTracking()
            .Include(x => x.LostReport)
            .Include(x => x.FoundReport)
            .Where(x => x.Id == id &&
                (x.RequesterId == userId ||
                 x.FoundReport.OwnerId == userId))
            .Select(x => new
            {
                Claim = x,
                Messages = db.ClaimMessages.AsNoTracking()
                    .Where(m => m.OwnershipClaimId == x.Id)
                    .OrderBy(m => m.CreatedAtUtc)
                    .ThenBy(m => m.Id)
                    .Take(MaxMessagesPerClaim)
                    .ToList()
            })
            .AsSingleQuery()
            .FirstOrDefaultAsync(ct);

        if (conversation is null ||
            !OwnershipClaimRules.CanReadMessages(
                conversation.Claim, userId))
            return Results.NotFound();

        var claim = conversation.Claim;

        return Results.Ok(new
        {
            claimId = id,
            canSend = OwnershipClaimRules.CanSendMessages(
                claim, userId),
            messages = conversation.Messages.Select(
                m => ClaimMessageResponse.From(
                    m, claim.RequesterId))
        });
    }
    private static async Task<IResult> SendAsync(
        Guid id, SendClaimMessageRequest request, ClaimsPrincipal principal,
        AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();

        var claim = await db.OwnershipClaims.AsNoTracking()
            .Include(x => x.LostReport).Include(x => x.FoundReport)
            .FirstOrDefaultAsync(x => x.Id == id &&
                (x.RequesterId == userId || x.FoundReport.OwnerId == userId), ct);
        if (claim is null || !OwnershipClaimRules.CanReadMessages(claim, userId))
            return Results.NotFound();
        if (!OwnershipClaimRules.CanSendMessages(claim, userId))
            return Results.Conflict(new { message = "Bu talep icin mesajlasma kapali." });

        if (!request.PrivacyReviewed)
            return Results.BadRequest(new { message = "Mesaj gizliligini kontrol edip onaylamalisiniz." });

        string body = (request.Body ?? "").Trim();
        if (body.Length is < 2 or > MaxBodyLength ||
            body.Any(char.IsControl))
            return Results.BadRequest(new { message = "Mesaj 2-500 karakterlik tek satirli metin olmali." });

        // No personally identifying text is echoed on rejection.
        if (SensitiveContentGuard.Analyze(null, body, null).RequiresReview)
            return Results.BadRequest(new
            {
                message = "Olası kisisel/iletisim bilgileri tespit edildi. Mesaji duzeltin."
            });

        // Atomic quota: claim-row write lock.
        // Serialize message writers across API instances using the database.
        await using var quotaTx = await db.Database.BeginTransactionAsync(ct);

        int locked = await db.OwnershipClaims
            .Where(x => x.Id == id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.Status, x => x.Status), ct);

        if (locked != 1)
            return Results.NotFound();

        // Recheck access after acquiring the database write lock.
        var lockedClaim = await db.OwnershipClaims.AsNoTracking()
            .Include(x => x.LostReport)
            .Include(x => x.FoundReport)
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (lockedClaim is null ||
            !OwnershipClaimRules.CanReadMessages(lockedClaim, userId))
            return Results.NotFound();

        if (!OwnershipClaimRules.CanSendMessages(lockedClaim, userId))
            return Results.Conflict(new
            {
                message = "Bu talep icin mesajlasma kapali."
            });
        int count = await db.ClaimMessages.CountAsync(x => x.OwnershipClaimId == id, ct);
        if (count >= MaxMessagesPerClaim)
            return Results.Conflict(new { message = "Bu basvurunun mesaj sinirina ulasildi." });

        var message = new ClaimMessage
        {
            OwnershipClaimId = id,
            SenderId = userId,
            Body = body,
            CreatedAtUtc = DateTime.UtcNow
        };
        db.ClaimMessages.Add(message);
        Guid recipientId = lockedClaim.RequesterId == userId
            ? lockedClaim.FoundReport.OwnerId
            : lockedClaim.RequesterId;
        UserNotificationService.Queue(
            db, recipientId, userId, UserNotificationKind.ClaimMessageReceived,
            id, $"claim-message:{message.Id:N}");
        await db.SaveChangesAsync(ct);
        await quotaTx.CommitAsync(ct);
        return Results.Created(
            $"/api/v1/claims/{id}/messages",
            ClaimMessageResponse.From(message, claim.RequesterId));
    }
}
