using System.Security.Claims;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;

namespace KayipEsya.Api.Endpoints;

/// <summary>
/// Authenticated, database-authorized requester-to-pickup-point text conversations.
/// Not encrypted end-to-end. Never return participant e-mail, phone or staff identifiers.
/// </summary>
public static class PickupConversationEndpoints
{
    private const int MaxMessagesPerConversation = 100;
    private sealed record StartConversationRequest(Guid PickupLocationId);
    private sealed record SendConversationMessageRequest(string? Body);
    private sealed record EditConversationMessageRequest(string? Body, int? Revision);

    private sealed record AuthorizedConversation(
        PickupConversation Conversation,
        PickupLocation Location,
        PickupLocationStaff? Assignment,
        UserRole Role);

    public static IEndpointRouteBuilder MapPickupConversationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/pickup-conversations")
            .WithTags("Pickup Conversations")
            .RequireAuthorization();

        group.MapPost("/", StartAsync).RequireRateLimiting("pickup-chat");
        group.MapGet("/mine", MineAsync);
        group.MapGet("/assigned", AssignedAsync);
        group.MapGet("/{id:guid}", GetAsync);
        group.MapGet("/{id:guid}/messages", MessagesAsync);
        group.MapPost("/{id:guid}/messages", SendAsync)
            .RequireRateLimiting("pickup-chat");
        group.MapPatch("/{id:guid}/messages/{messageId:guid}", EditAsync)
            .RequireRateLimiting("pickup-chat");
        group.MapDelete("/{id:guid}/messages/{messageId:guid}", DeleteAsync)
            .RequireRateLimiting("pickup-chat");
        group.MapPatch("/{id:guid}/close", CloseAsync);
        return app;
    }

    private static object Summary(PickupConversation conversation) => new
    {
        conversation.Id,
        conversation.PickupLocationId,
        conversation.Status,
        conversation.CreatedAtUtc,
        conversation.ClosedAtUtc
    };

    private static async Task<AuthorizedConversation?> GetAuthorizedAsync(
        Guid id, Guid userId, AppDbContext db, CancellationToken ct)
    {
        if (id == Guid.Empty || userId == Guid.Empty)
            return null;

        // Do not trust any role supplied by the request or stored in an old JWT.
        UserRole? role = await db.Users.AsNoTracking()
            .Where(x => x.Id == userId)
            .Select(x => (UserRole?)x.Role)
            .FirstOrDefaultAsync(ct);
        if (!role.HasValue || !Enum.IsDefined(role.Value))
            return null;

        PickupConversation? conversation = await db.PickupConversations
            .AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (conversation is null)
            return null;

        PickupLocation? location = await db.PickupLocations
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == conversation.PickupLocationId, ct);
        if (location is null)
            return null;

        PickupLocationStaff? assignment = null;
        if (conversation.RequesterId != userId && role.Value >= UserRole.Staff)
        {
            assignment = await db.PickupLocationStaff.AsNoTracking()
                .FirstOrDefaultAsync(x =>
                    x.PickupLocationId == conversation.PickupLocationId &&
                    x.UserId == userId && x.IsActive, ct);
        }

        if (!PickupConversationRules.CanRead(conversation, location,
            userId, assignment, role))
            return null;

        return new AuthorizedConversation(conversation, location, assignment, role.Value);
    }

    private static async Task<IResult> StartAsync(
        StartConversationRequest request, ClaimsPrincipal principal,
        AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid requesterId))
            return Results.Unauthorized();
        if (request.PickupLocationId == Guid.Empty)
            return Results.BadRequest(new { message = "Teslim noktasi gecersiz." });

        bool requesterExists = await db.Users.AsNoTracking()
            .AnyAsync(x => x.Id == requesterId, ct);
        if (!requesterExists)
            return Results.Unauthorized();

        var location = await db.PickupLocations.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.PickupLocationId, ct);
        if (!PickupConversationRules.CanStart(location, requesterId) ||
            !PickupLocationRules.CanDisplayOnMap(location))
            return Results.NotFound();

        var existing = await db.PickupConversations.AsNoTracking()
            .FirstOrDefaultAsync(x => x.RequesterId == requesterId &&
                x.PickupLocationId == request.PickupLocationId, ct);
        if (existing is not null)
            return Results.Ok(Summary(existing)); // Never reopen a closed conversation.

        var conversation = new PickupConversation
        {
            RequesterId = requesterId,
            PickupLocationId = request.PickupLocationId
        };
        db.PickupConversations.Add(conversation);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The unique database constraint handles parallel starts.
            db.ChangeTracker.Clear();
            bool duplicate = await db.PickupConversations.AsNoTracking()
                .AnyAsync(x => x.RequesterId == requesterId &&
                    x.PickupLocationId == request.PickupLocationId, ct);
            if (duplicate)
                return Results.Conflict(new { message = "Gorusme zaten mevcut. Listeyi yenileyin." });
            throw;
        }
        return Results.Created($"/api/v1/pickup-conversations/{conversation.Id}",
            Summary(conversation));
    }

    private static async Task<IResult> MineAsync(
        ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();
        if (!await db.Users.AsNoTracking().AnyAsync(x => x.Id == userId, ct))
            return Results.Unauthorized();

        var conversations = await db.PickupConversations.AsNoTracking()
            .Where(x => x.RequesterId == userId)
            .OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(100).ToListAsync(ct);
        return Results.Ok(conversations.Select(Summary));
    }

    private static async Task<IResult> AssignedAsync(
        ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();
        UserRole? role = await db.Users.AsNoTracking()
            .Where(x => x.Id == userId)
            .Select(x => (UserRole?)x.Role).FirstOrDefaultAsync(ct);
        if (!role.HasValue || !Enum.IsDefined(role.Value) || role.Value < UserRole.Staff)
            return Results.Forbid();

        var activeLocations = db.PickupLocationStaff.AsNoTracking()
            .Where(x => x.UserId == userId && x.IsActive)
            .Join(db.PickupLocations.AsNoTracking()
                    .Where(x => x.IsVerified && x.IsActive),
                assignment => assignment.PickupLocationId,
                location => location.Id,
                (assignment, location) => location.Id);

        var conversations = await db.PickupConversations.AsNoTracking()
            .Where(x => activeLocations.Contains(x.PickupLocationId))
            .OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Take(100).ToListAsync(ct);
        return Results.Ok(conversations.Select(Summary));
    }

    private static async Task<IResult> GetAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();
        var access = await GetAuthorizedAsync(id, userId, db, ct);
        return access is null ? Results.NotFound() : Results.Ok(Summary(access.Conversation));
    }

    private static async Task<IResult> MessagesAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();
        if (await GetAuthorizedAsync(id, userId, db, ct) is null)
            return Results.NotFound();

        var latest = await db.PickupConversationMessages.AsNoTracking()
            .Where(x => x.PickupConversationId == id)
            .OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id)
            .Take(100).ToListAsync(ct);
        latest.Reverse();
        return Results.Ok(latest.Select(x => new
        {
            x.Id,
            Body = x.DeletedAtUtc.HasValue ? string.Empty : x.Body,
            x.CreatedAtUtc,
            IsMine = x.SenderId == userId,
            EditedAtUtc = AsUtc(x.EditedAtUtc),
            DeletedAtUtc = AsUtc(x.DeletedAtUtc),
            x.Revision
        }));
    }

    private static async Task<IResult> SendAsync(
        Guid id, SendConversationMessageRequest request,
        ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();
        if (!PickupConversationRules.IsValidMessage(request.Body))
            return Results.BadRequest(new { message = "Mesaj 2-500 karakter olmali; kontrol karakteri bulunamaz." });
        if (SensitiveContentGuard.Analyze(null, request.Body, null).RequiresReview)
            return Results.BadRequest(new { message = "Mesaj olasi kisisel veya iletisim bilgileri iceriyor." });
        // Prevent unauthorized clients from ever locking another user's chat row.
        var preflight = await GetAuthorizedAsync(id, userId, db, ct);
        if (preflight is null)
            return Results.NotFound();
        if (!PickupConversationRules.CanSend(preflight.Conversation, preflight.Location,
            userId, preflight.Assignment, preflight.Role))
            return Results.Conflict(new { message = "Bu gorusmeye mesaj gonderilemiyor." });

        // All message writes for one conversation serialize on its existing row.
        // Also serializes with a requester closing the same conversation.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        int locked = await db.PickupConversations
            .Where(x => x.Id == id && x.Status == PickupConversationStatus.Open)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.Status, x => x.Status), ct);
        if (locked != 1)
        {
            bool exists = await db.PickupConversations.AsNoTracking()
                .AnyAsync(x => x.Id == id, ct);
            // No metadata about other users' closed conversations.
            if (!exists)
                return Results.NotFound();
            var accessToClosed = await GetAuthorizedAsync(id, userId, db, ct);
            return accessToClosed is null ? Results.NotFound() :
                Results.Conflict(new { message = "Gorusme mesaj gonderimine kapali." });
        }

        var access = await GetAuthorizedAsync(id, userId, db, ct);
        if (access is null)
            return Results.NotFound();
        if (!PickupConversationRules.CanSend(access.Conversation, access.Location,
            userId, access.Assignment, access.Role))
            return Results.Conflict(new { message = "Bu gorusmeye mesaj gonderilemiyor." });

        int count = await db.PickupConversationMessages.AsNoTracking()
            .CountAsync(x => x.PickupConversationId == id, ct);
        if (count >= MaxMessagesPerConversation)
            return Results.Conflict(new { message = "Bu gorusme icin 100 mesaj sinirina ulasildi." });

        var message = new PickupConversationMessage
        {
            PickupConversationId = id,
            SenderId = userId,
            Body = request.Body!
        };
        db.PickupConversationMessages.Add(message);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Json(new
        {
            message.Id,
            message.Body,
            message.CreatedAtUtc,
            IsMine = true,
            EditedAtUtc = AsUtc(message.EditedAtUtc),
            DeletedAtUtc = AsUtc(message.DeletedAtUtc),
            message.Revision
        }, statusCode: StatusCodes.Status201Created);
    }

    private static DateTime? AsUtc(DateTime? value) => value.HasValue
        ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : null;

    private static Task<IResult> EditAsync(
        Guid id, Guid messageId, EditConversationMessageRequest request,
        ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
        MutateAsync(id, messageId, request.Revision, request.Body,
            false, principal, db, ct);

    private static Task<IResult> DeleteAsync(
        Guid id, Guid messageId, int? revision,
        ClaimsPrincipal principal, AppDbContext db, CancellationToken ct) =>
        MutateAsync(id, messageId, revision, null, true, principal, db, ct);

    private static async Task<IResult> MutateAsync(
        Guid id, Guid messageId, int? revision, string? body, bool delete,
        ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();

        // Check current database role and assignment before taking a write lock.
        if (await GetAuthorizedAsync(id, userId, db, ct) is null)
            return Results.NotFound();

        if (revision is null or < 0)
            return Results.BadRequest(new { message = "Gecerli mesaj surumu gerekli." });
        if (!delete)
        {
            if (!PickupConversationRules.IsValidMessage(body))
                return Results.BadRequest(new { message = "Mesaj 2-500 karakter olmali; kontrol karakteri bulunamaz." });
            if (SensitiveContentGuard.Analyze(null, body, null).RequiresReview)
                return Results.BadRequest(new { message = "Mesaj olasi kisisel veya iletisim bilgileri iceriyor." });
        }

        // Same parent-row lock as SendAsync and CloseAsync; keep tombstones in quota.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        int locked = await db.PickupConversations.Where(x => x.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, x => x.Status), ct);
        if (locked != 1)
            return Results.NotFound();

        var access = await GetAuthorizedAsync(id, userId, db, ct);
        if (access is null)
            return Results.NotFound();

        var mine = db.PickupConversationMessages.Where(x => x.Id == messageId &&
            x.PickupConversationId == id && x.SenderId == userId);
        var current = await mine.AsNoTracking().FirstOrDefaultAsync(ct);
        if (current is null)
            return Results.NotFound();
        if (!PickupConversationRules.CanSend(access.Conversation, access.Location,
            userId, access.Assignment, access.Role))
            return Results.Conflict(new { message = "Bu gorusmeye mesaj gonderilemiyor." });
        if (current.DeletedAtUtc.HasValue || current.Revision != revision.Value ||
            current.Revision == int.MaxValue)
            return Results.Conflict(new { message = "Mesaj degismis veya silinmis. Listeyi yenileyin." });

        var writable = mine.Where(x => x.Revision == revision.Value && x.DeletedAtUtc == null);
        DateTime now = DateTime.UtcNow;
        int changed;
        if (delete)
        {
            changed = await writable.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Body, string.Empty)
                .SetProperty(x => x.DeletedAtUtc, (DateTime?)now)
                .SetProperty(x => x.Revision, x => x.Revision + 1), ct);
        }
        else
        {
            changed = await writable.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Body, body!)
                .SetProperty(x => x.EditedAtUtc, (DateTime?)now)
                .SetProperty(x => x.Revision, x => x.Revision + 1), ct);
        }
        if (changed != 1)
            return Results.Conflict(new { message = "Mesaj degismis. Listeyi yenileyin." });

        var updated = await mine.AsNoTracking().SingleAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new
        {
            updated.Id,
            Body = updated.DeletedAtUtc.HasValue ? string.Empty : updated.Body,
            updated.CreatedAtUtc,
            IsMine = true,
            EditedAtUtc = AsUtc(updated.EditedAtUtc),
            DeletedAtUtc = AsUtc(updated.DeletedAtUtc),
            updated.Revision
        });
    }

    private static async Task<IResult> CloseAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();
        if (!await db.Users.AsNoTracking().AnyAsync(x => x.Id == userId, ct))
            return Results.Unauthorized();
        // Only the requester can close their conversation, never a staff member.
        int changed = await db.PickupConversations
            .Where(x => x.Id == id && x.RequesterId == userId &&
                x.Status == PickupConversationStatus.Open)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.Status, PickupConversationStatus.Closed)
                .SetProperty(x => x.ClosedAtUtc, DateTime.UtcNow), ct);
        if (changed == 1)
            return Results.Ok(new { id, status = PickupConversationStatus.Closed });

        bool mine = await db.PickupConversations.AsNoTracking()
            .AnyAsync(x => x.Id == id && x.RequesterId == userId, ct);
        return mine ? Results.Conflict(new { message = "Gorusme zaten kapali." }) : Results.NotFound();
    }
}
