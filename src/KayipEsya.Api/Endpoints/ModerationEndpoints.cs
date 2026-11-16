using System.Security.Claims;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KayipEsya.Api.Endpoints;

/// <summary>
/// Authenticated users may report only a visible active item report or
/// an ownership claim in which they directly participate.
/// The endpoint never changes the report's visibility or ownership status.
/// </summary>
public static class ModerationEndpoints
{
    public sealed record CreateFlagRequest(
        ModerationTargetType TargetType, Guid TargetId,
        ModerationReason Reason, string? Note);

    public static IEndpointRouteBuilder MapModerationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/moderation")
            .WithTags("Moderation").RequireAuthorization();
        group.MapPost("/flags", FlagAsync).RequireRateLimiting("moderation");
        group.MapGet("/mine", MineAsync);
        return app;
    }

    private static async Task<IResult> FlagAsync(
        CreateFlagRequest input, ClaimsPrincipal principal,
        AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out var userId))
            return Results.Unauthorized();

        string note = input.Note?.Trim() ?? "";
        if (!Enum.IsDefined(input.TargetType) || !Enum.IsDefined(input.Reason) ||
            input.TargetId == Guid.Empty || note.Length is < 10 or > 500)
            return Results.BadRequest(new
            {
                message = "Invalid target, reason or note (10-500 characters required)."
            });

        bool visible = input.TargetType switch
        {
            ModerationTargetType.Report => await db.Reports.AsNoTracking()
                .AnyAsync(r => r.Id == input.TargetId &&
                    r.Status == ReportStatus.Active && !r.IsHidden && r.OwnerId != userId, ct),
            ModerationTargetType.OwnershipClaim => await db.OwnershipClaims.AsNoTracking()
                .AnyAsync(c => c.Id == input.TargetId &&
                    (c.RequesterId == userId || c.FoundReport.OwnerId == userId), ct),
            _ => false
        };
        // Do not disclose whether a private/other user's object exists.
        if (!visible) return Results.NotFound();

        if (await db.ModerationCases.AnyAsync(c => c.ReporterId == userId &&
            c.TargetType == input.TargetType && c.TargetId == input.TargetId, ct))
            return Results.Conflict(new { message = "A report for this item already exists." });

        var moderation = new ModerationCase
        {
            ReporterId = userId,
            TargetId = input.TargetId,
            TargetType = input.TargetType,
            Reason = input.Reason,
            Note = note
        };
        db.ModerationCases.Add(moderation);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (
            e.InnerException is SqliteException { SqliteErrorCode: 19 } ||
            e.InnerException is PostgresException { SqlState: "23505" })
        {
            return Results.Conflict(new { message = "A report for this item already exists." });
        }
        return Results.Created($"/api/v1/moderation/mine",
            new { moderation.Id, moderation.Status, moderation.CreatedAtUtc });
    }

    private static async Task<IResult> MineAsync(
        ClaimsPrincipal principal, AppDbContext db,
        CancellationToken ct, int offset = 0, int limit = 20)
    {
        if (!CurrentUser.TryGetId(principal, out var userId))
            return Results.Unauthorized();
        if (offset is < 0 or > 10000 || limit is < 1 or > 100)
            return Results.BadRequest(new { message = "Invalid pagination." });

        var cases = await db.ModerationCases.AsNoTracking()
            .Where(c => c.ReporterId == userId)
            .OrderByDescending(c => c.CreatedAtUtc).ThenBy(c => c.Id)
            .Skip(offset).Take(limit)
            .Select(c => new
            {
                c.Id, c.TargetType, c.TargetId, c.Reason,
                c.Status, c.CreatedAtUtc, c.ReviewedAtUtc
            }).ToListAsync(ct);

        return Results.Ok(cases);
    }
}
