using System.Security.Claims;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Endpoints;

/// <summary>
/// JWT-protected admin API with database roles. No public role mutation or
/// private photo download endpoints. Role changes require an explicit
/// bootstrap allowlist account and are auditable.
/// </summary>
public static class AdminEndpoints
{
    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/v1/admin")
            .WithTags("Administration").RequireAuthorization();

        admin.AddEndpointFilter(async (context, next) =>
        {
            if (!CurrentUser.TryGetId(context.HttpContext.User, out Guid userId))
                return Results.Forbid();

            var services = context.HttpContext.RequestServices;
            var config = services.GetRequiredService<IConfiguration>();
            var db = services.GetRequiredService<AppDbContext>();

            // Never trust JWT role claims: query the currently persisted role
            // for each request to enforce immediate revocation.
            var user = await db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == userId,
                    context.HttpContext.RequestAborted);
            if (user is null ||
                !AdminAccess.HasMinimumRole(userId, user.Role, config, UserRole.Staff))
                return Results.Forbid();
            return await next(context);
        });

        admin.MapGet("/summary", SummaryAsync);
        admin.MapGet("/users", UsersAsync);
        admin.MapGet("/reports", ReportsAsync);
        admin.MapGet("/claims", ClaimsAsync);
        admin.MapGet("/audit", AuditAsync);
        admin.MapPut("/users/{id:guid}/role", SetRoleAsync);
        return app;
    }

    private static async Task<IResult> SummaryAsync(AppDbContext db, CancellationToken ct)
    {
        var users = await db.Users.CountAsync(ct);
        var activeLost = await db.Reports.CountAsync(r =>
            r.Status == ReportStatus.Active && r.ReportType == ReportType.Lost, ct);
        var activeFound = await db.Reports.CountAsync(r =>
            r.Status == ReportStatus.Active && r.ReportType == ReportType.Found, ct);
        var resolvedReports = await db.Reports.CountAsync(r =>
            r.Status == ReportStatus.Resolved, ct);
        var pendingClaims = await db.OwnershipClaims.CountAsync(c =>
            c.Status == OwnershipClaimStatus.Pending, ct);
        var approvedClaims = await db.OwnershipClaims.CountAsync(c =>
            c.Status == OwnershipClaimStatus.Approved, ct);
        var deliveredClaims = await db.OwnershipClaims.CountAsync(c =>
            c.Status == OwnershipClaimStatus.Delivered, ct);

        return Results.Ok(new
        {
            users,
            activeLost,
            activeFound,
            resolvedReports,
            pendingClaims,
            approvedClaims,
            deliveredClaims
        });
    }

    private static async Task<IResult> UsersAsync(
        AppDbContext db, IConfiguration config, ClaimsPrincipal principal,
        CancellationToken ct, int offset = 0, int limit = 20)
    {
        if (!await CanAccessAsync(db, config, principal, UserRole.Moderator, ct))
            return Results.Forbid();
        if (!ValidPaging(offset, limit)) return InvalidPaging();
        var users = await db.Users.AsNoTracking()
            .OrderByDescending(u => u.CreatedAtUtc).ThenBy(u => u.Id)
            .Skip(offset).Take(limit)
            .Select(u => new { u.Id, u.DisplayName, u.Role, u.CreatedAtUtc })
            .ToListAsync(ct);
        return Results.Ok(users);
    }

    private static async Task<IResult> ReportsAsync(
        AppDbContext db, CancellationToken ct,
        string? status = null, string? reportType = null,
        int offset = 0, int limit = 20)
    {
        if (!ValidPaging(offset, limit)) return InvalidPaging();
        var query = db.Reports.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<ReportStatus>(status, true, out var requestedStatus) ||
                !Enum.IsDefined(requestedStatus))
                return Results.BadRequest(new { message = "Invalid report status." });
            query = query.Where(r => r.Status == requestedStatus);
        }
        if (!string.IsNullOrWhiteSpace(reportType))
        {
            if (!Enum.TryParse<ReportType>(reportType, true, out var requestedType) ||
                !Enum.IsDefined(requestedType))
                return Results.BadRequest(new { message = "Invalid report type." });
            query = query.Where(r => r.ReportType == requestedType);
        }

        var reports = await query
            .OrderByDescending(r => r.CreatedAtUtc).ThenBy(r => r.Id)
            .Skip(offset).Take(limit)
            .Select(r => new
            {
                r.Id, r.OwnerId, r.ReportType, r.Status,
                r.Category, r.Title, r.LocationText, r.CreatedAtUtc
            }).ToListAsync(ct);
        return Results.Ok(reports);
    }

    private static async Task<IResult> ClaimsAsync(
        AppDbContext db, CancellationToken ct,
        string? status = null, int offset = 0, int limit = 20)
    {
        if (!ValidPaging(offset, limit)) return InvalidPaging();
        var query = db.OwnershipClaims.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<OwnershipClaimStatus>(status, true,
                    out var requestedStatus) || !Enum.IsDefined(requestedStatus))
                return Results.BadRequest(new { message = "Invalid claim status." });
            query = query.Where(c => c.Status == requestedStatus);
        }

        var claims = await query
            .OrderByDescending(c => c.CreatedAtUtc).ThenBy(c => c.Id)
            .Skip(offset).Take(limit)
            .Select(c => new
            {
                c.Id, c.LostReportId, c.FoundReportId, c.RequesterId,
                c.Status, c.CreatedAtUtc, c.ReviewedAtUtc, c.DeliveredAtUtc
            }).ToListAsync(ct);
        return Results.Ok(claims);
    }

    public sealed record UpdateUserRoleRequest(UserRole Role);

    private static async Task<bool> CanAccessAsync(
        AppDbContext db, IConfiguration config, ClaimsPrincipal principal,
        UserRole minimumRole, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid actorId)) return false;
        var role = await db.Users.AsNoTracking()
            .Where(u => u.Id == actorId)
            .Select(u => (UserRole?)u.Role)
            .FirstOrDefaultAsync(ct);
        return role is UserRole current &&
            AdminAccess.HasMinimumRole(actorId, current, config, minimumRole);
    }

    private static async Task<IResult> AuditAsync(
        AppDbContext db, IConfiguration config, ClaimsPrincipal principal,
        CancellationToken ct, int offset = 0, int limit = 20)
    {
        if (!await CanAccessAsync(db, config, principal, UserRole.Administrator, ct))
            return Results.Forbid();
        if (!ValidPaging(offset, limit)) return InvalidPaging();
        var rows = await db.AdminAuditLogs.AsNoTracking()
            .OrderByDescending(a => a.OccurredAtUtc).ThenBy(a => a.Id)
            .Skip(offset).Take(limit)
            .Select(a => new
            {
                a.Id, a.ActorId, a.TargetUserId, a.Action,
                a.OldRole, a.NewRole, a.OccurredAtUtc
            }).ToListAsync(ct);
        return Results.Ok(rows);
    }

    private static async Task<IResult> SetRoleAsync(
        Guid id, UpdateUserRoleRequest request, ClaimsPrincipal principal,
        AppDbContext db, IConfiguration config, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid actorId) ||
            !AdminAccess.IsConfiguredAdmin(actorId, config))
            return Results.Forbid();

        if (!Enum.IsDefined(request.Role))
            return Results.BadRequest(new { message = "Invalid user role." });

        var target = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (target is null) return Results.NotFound();

        if (target.Role == request.Role)
            return Results.Ok(new { target.Id, target.Role, changed = false });

        var oldRole = target.Role;
        target.Role = request.Role;

        // Role update + audit entry are written atomically by EF SaveChanges.
        db.AdminAuditLogs.Add(new AdminAuditLog
        {
            ActorId = actorId,
            TargetUserId = target.Id,
            Action = "user_role_changed",
            OldRole = oldRole,
            NewRole = request.Role
        });
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { target.Id, target.Role, changed = true });
    }

    private static bool ValidPaging(int offset, int limit) =>
        offset is >= 0 and <= 10000 && limit is >= 1 and <= 100;

    private static IResult InvalidPaging() =>
        Results.BadRequest(new { message = "offset must be 0-10000 and limit 1-100." });
}
