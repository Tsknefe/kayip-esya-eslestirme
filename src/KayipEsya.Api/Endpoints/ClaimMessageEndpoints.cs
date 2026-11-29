using System.Security.Claims;
using Microsoft.Data.Sqlite;
using Npgsql;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Endpoints;

// No recipient identity, email, phone, password hash, report description,
// private attachment or administrative data is returned by this endpoint.
public sealed record SendClaimMessageRequest(string? Body, bool PrivacyReviewed, Guid MessageId);
public sealed record EditClaimMessageRequest(string? Body, bool PrivacyReviewed, int? Revision);
public sealed record ClaimMessageResponse(
    Guid Id, Guid OwnershipClaimId, string SenderRole, string Body,
    DateTime CreatedAtUtc, DateTime? EditedAtUtc = null,
    DateTime? DeletedAtUtc = null, int Revision = 0)
{
    // CreatedAtUtc is always written in UTC. SQLite materialization may lose
    // DateTimeKind, so both first-write and replay responses must serialize UTC.
    public static ClaimMessageResponse From(ClaimMessage m, Guid requesterId) =>
        new(m.Id, m.OwnershipClaimId,
            m.SenderId == requesterId ? "requester" : "finder",
            m.DeletedAtUtc.HasValue ? string.Empty : m.Body,
            DateTime.SpecifyKind(m.CreatedAtUtc, DateTimeKind.Utc),
            AsUtc(m.EditedAtUtc), AsUtc(m.DeletedAtUtc), m.Revision);

    private static DateTime? AsUtc(DateTime? value) => value.HasValue
        ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : null;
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
        group.MapPatch("/{messageId:guid}", EditAsync).RequireRateLimiting("claim-messages");
        group.MapDelete("/{messageId:guid}", DeleteAsync).RequireRateLimiting("claim-messages");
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
    private static Task<IResult> EditAsync(
        Guid id, Guid messageId, EditClaimMessageRequest request,
        ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
        MutateAsync(id, messageId, request.Revision, request.Body,
            request.PrivacyReviewed, false, principal, db, ct);

    private static Task<IResult> DeleteAsync(
        Guid id, Guid messageId, int? revision,
        ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
        MutateAsync(id, messageId, revision, null, false, true, principal, db, ct);

    private static async Task<IResult> MutateAsync(
        Guid id, Guid messageId, int? revision, string? requestedBody,
        bool privacyReviewed, bool delete, ClaimsPrincipal principal,
        AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();

        // Reject outsiders before taking a write lock. Repeat all access checks
        // inside the transaction, using the same claim row as SendAsync.
        var preflight = await db.OwnershipClaims.AsNoTracking()
            .Include(x => x.LostReport).Include(x => x.FoundReport)
            .FirstOrDefaultAsync(x => x.Id == id &&
                (x.RequesterId == userId || x.FoundReport.OwnerId == userId), ct);
        if (preflight is null || !OwnershipClaimRules.CanReadMessages(preflight, userId))
            return Results.NotFound();

        if (revision is null or < 0)
            return Results.BadRequest(new { message = "Gecerli mesaj surumu gerekli." });
        string body = (requestedBody ?? "").Trim();
        if (!delete)
        {
            if (!privacyReviewed)
                return Results.BadRequest(new { message = "Mesaj gizliligini kontrol edip onaylamalisiniz." });
            if (body.Length is < 2 or > MaxBodyLength || body.Any(char.IsControl))
                return Results.BadRequest(new { message = "Mesaj 2-500 karakterlik tek satirli metin olmali." });
            if (SensitiveContentGuard.Analyze(null, body, null).RequiresReview)
                return Results.BadRequest(new { message = "Olasi kisisel/iletisim bilgileri tespit edildi." });
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        int locked = await db.OwnershipClaims.Where(x => x.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, x => x.Status), ct);
        if (locked != 1)
            return Results.NotFound();

        var claim = await db.OwnershipClaims.AsNoTracking()
            .Include(x => x.LostReport).Include(x => x.FoundReport)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (claim is null || !OwnershipClaimRules.CanReadMessages(claim, userId))
            return Results.NotFound();

        // Scope by both conversation and author. No identity or body leaks.
        var mine = db.ClaimMessages.Where(x => x.Id == messageId &&
            x.OwnershipClaimId == id && x.SenderId == userId);
        var current = await mine.AsNoTracking().FirstOrDefaultAsync(ct);
        if (current is null)
            return Results.NotFound();
        if (!OwnershipClaimRules.CanSendMessages(claim, userId))
            return Results.Conflict(new { message = "Bu talep icin mesajlasma kapali." });
        if (current.DeletedAtUtc.HasValue || current.Revision != revision.Value ||
            current.Revision == int.MaxValue)
            return Results.Conflict(new { message = "Mesaj degismis veya silinmis. Listeyi yenileyin." });

        var writable = mine.Where(x => x.Revision == revision.Value && x.DeletedAtUtc == null);
        DateTime now = DateTime.UtcNow;
        int changed;
        if (delete)
        {
            // Keep a content-free tombstone; it still consumes the original quota.
            changed = await writable.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Body, string.Empty)
                .SetProperty(x => x.DeletedAtUtc, (DateTime?)now)
                .SetProperty(x => x.Revision, x => x.Revision + 1), ct);
        }
        else
        {
            changed = await writable.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Body, body)
                .SetProperty(x => x.EditedAtUtc, (DateTime?)now)
                .SetProperty(x => x.Revision, x => x.Revision + 1), ct);
        }
        if (changed != 1)
            return Results.Conflict(new { message = "Mesaj degismis. Listeyi yenileyin." });

        // Read the actual persisted precision before releasing the write lock.
        var updated = await mine.AsNoTracking().SingleAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(ClaimMessageResponse.From(updated, claim.RequesterId));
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
        // A previously committed request can be replayed even if the claim later closes.
        // Access is rechecked inside the database transaction before returning anything.
        if (!request.PrivacyReviewed)
            return Results.BadRequest(new { message = "Mesaj gizliligini kontrol edip onaylamalisiniz." });
        if (request.MessageId == Guid.Empty)
            return Results.BadRequest(new { message = "Mesaj islem kimligi gerekli." });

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

        // ClaimMessages.Id is already a database PK. Reusing it as a request
        // identity ensures exactly one committed row for each supplied UUID.
        // The per-claim write lock serializes same-claim retries across processes.
        var existing = await db.ClaimMessages.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.MessageId, ct);
        if (existing is not null)
        {
            if (existing.OwnershipClaimId != id || existing.SenderId != userId ||
                existing.Revision != 0 || existing.DeletedAtUtc.HasValue ||
                existing.EditedAtUtc.HasValue ||
                !string.Equals(existing.Body, body, StringComparison.Ordinal))
                return Results.Conflict(new { message = "Mesaj islem kimligi baska bir islemde kullanilmis." });

            // No quota increment, second message, or duplicate notification.
            return Results.Ok(ClaimMessageResponse.From(existing, lockedClaim.RequesterId));
        }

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
            Id = request.MessageId,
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
        try
        {
            await db.SaveChangesAsync(ct);
            await quotaTx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: "PK_ClaimMessages"
            } ||
            ex.InnerException is SqliteException { SqliteExtendedErrorCode: 1555 })
        {
            // A UUID collision with another claim is not an idempotent replay.
            await quotaTx.RollbackAsync(CancellationToken.None);
            return Results.Conflict(new { message = "Mesaj islem kimligi baska bir islemde kullanilmis." });
        }
        // PostgreSQL persists timestamp values with microsecond precision.
        // Reload the committed row before building the first response so it
        // matches subsequent idempotent replays exactly on every provider.
        await db.Entry(message).ReloadAsync(ct);
        return Results.Created(
            $"/api/v1/claims/{id}/messages",
            ClaimMessageResponse.From(message, claim.RequesterId));
    }
}
