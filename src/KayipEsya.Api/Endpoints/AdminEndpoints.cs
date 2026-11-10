using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Endpoints;

/// <summary>
/// Phase 28.1: read-only, JWT-protected admin API. No role mutation or
/// private photo download endpoints. Every request checks current
/// admin allowlist AND that the corresponding user still exists.
/// </summary>
public static class AdminEndpoints
{
    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/v1/admin")
            .WithTags("Administration").RequireAuthorization();

        admin.AddEndpointFilter(async (context, next) =>
        {
            var principal = context.HttpContext.User;
            var services = context.HttpContext.RequestServices;
            var configuration = services.GetRequiredService<IConfiguration>();

            if (!AdminAccess.IsConfiguredAdmin(principal, configuration) ||
                !CurrentUser.TryGetId(principal, out Guid userId))
                return Results.Forbid();

            var db = services.GetRequiredService<AppDbContext>();
            bool stillExists = await db.Users.AsNoTracking()
                .AnyAsync(u => u.Id == userId,
                    context.HttpContext.RequestAborted);
            if (!stillExists) return Results.Forbid();

            return await next(context);
        });

        admin.MapGet("/summary", SummaryAsync);
        admin.MapGet("/users", UsersAsync);
        admin.MapGet("/reports", ReportsAsync);
        admin.MapGet("/claims", ClaimsAsync);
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
        AppDbContext db, CancellationToken ct, int offset = 0, int limit = 20)
    {
        if (!ValidPaging(offset, limit)) return InvalidPaging();
        var users = await db.Users.AsNoTracking()
            .OrderByDescending(u => u.CreatedAtUtc).ThenBy(u => u.Id)
            .Skip(offset).Take(limit)
            .Select(u => new { u.Id, u.DisplayName, u.CreatedAtUtc })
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

    private static bool ValidPaging(int offset, int limit) =>
        offset is >= 0 and <= 10000 && limit is >= 1 and <= 100;

    private static IResult InvalidPaging() =>
        Results.BadRequest(new { message = "offset must be 0-10000 and limit 1-100." });
}
