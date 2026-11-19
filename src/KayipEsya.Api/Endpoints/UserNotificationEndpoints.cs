using System.Security.Claims;
using KayipEsya.Api.Data;
using KayipEsya.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Endpoints;

/// <summary>
/// Private, bounded in-app notification feed. No e-mail, display name,
/// message body, event key, or other participant details are returned.
/// This is not a public feed and has no push provider dependency.
/// </summary>
public static class UserNotificationEndpoints
{
    public static IEndpointRouteBuilder MapUserNotificationEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/notifications")
            .RequireAuthorization()
            .RequireRateLimiting("notification-center")
            .WithTags("User Notifications");

        group.MapGet("/", ListAsync);
        group.MapGet("/unread-count", CountUnreadAsync);
        group.MapPost("/{id:guid}/read", MarkReadAsync);
        return app;
    }

    private static async Task<IResult> ListAsync(
        ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();

        if (!await db.Users.AsNoTracking().AnyAsync(x => x.Id == userId, ct))
            return Results.Unauthorized();

        var list = await db.UserNotifications.AsNoTracking()
            .Where(x => x.RecipientId == userId)
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Take(50)
            .Select(x => new
            {
                x.Id,
                x.Kind,
                x.ResourceId,
                x.CreatedAtUtc,
                IsRead = x.ReadAtUtc != null
            })
            .ToListAsync(ct);

        return Results.Ok(list);
    }

    private static async Task<IResult> CountUnreadAsync(
        ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();

        if (!await db.Users.AsNoTracking().AnyAsync(x => x.Id == userId, ct))
            return Results.Unauthorized();

        int count = await db.UserNotifications.AsNoTracking()
            .CountAsync(x => x.RecipientId == userId && x.ReadAtUtc == null, ct);
        return Results.Ok(new { unreadCount = count });
    }

    private static async Task<IResult> MarkReadAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();

        if (!await db.Users.AsNoTracking().AnyAsync(x => x.Id == userId, ct))
            return Results.Unauthorized();

        DateTime now = DateTime.UtcNow;
        int changed = await db.UserNotifications
            .Where(x => x.Id == id && x.RecipientId == userId &&
                x.ReadAtUtc == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.ReadAtUtc, now), ct);

        if (changed == 1)
            return Results.NoContent();

        bool mine = await db.UserNotifications.AsNoTracking()
            .AnyAsync(x => x.Id == id && x.RecipientId == userId, ct);
        return mine ? Results.NoContent() : Results.NotFound();
    }
}
