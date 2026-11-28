using System.Security.Claims;
using System.Net.Mail;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Npgsql;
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

        admin.MapGet("/me", MeAsync);
        admin.MapGet("/summary", SummaryAsync);
        admin.MapGet("/users", UsersAsync);
        admin.MapPost("/students", CreateStudentAsync);
        admin.MapGet("/reports", ReportsAsync);
        admin.MapGet("/claims", ClaimsAsync);
        admin.MapGet("/audit", AuditAsync);
        admin.MapPut("/users/{id:guid}/role", SetRoleAsync);
        admin.MapGet("/moderation", ModerationQueueAsync);
        admin.MapGet("/moderation/{id:guid}", ModerationDetailAsync);
        admin.MapPut("/moderation/{id:guid}/decision", DecideModerationAsync);
        admin.MapPut("/reports/{id:guid}/visibility", SetReportVisibilityAsync);
        admin.MapGet("/visibility-audit", VisibilityAuditAsync);
        return app;
    }

    /// <summary>
    /// Bootstrap and stored roles are intentionally reported separately.
    /// The flags are for UI rendering only; endpoint policy is authoritative.
    /// </summary>
    private static async Task<IResult> MeAsync(
        ClaimsPrincipal principal, AppDbContext db,
        IConfiguration config, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out var userId))
            return Results.Forbid();

        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Id, u.DisplayName, u.Role })
            .FirstOrDefaultAsync(ct);
        if (user is null) return Results.Forbid();

        bool bootstrap = AdminAccess.IsConfiguredAdmin(userId, config);
        return Results.Ok(new
        {
            user.Id,
            user.DisplayName,
            role = user.Role,
            bootstrapAdministrator = bootstrap,
            capabilities = AdminAccess.DescribeCapabilities(user.Role, bootstrap)
        });
    }

    private static async Task<IResult> SummaryAsync(AppDbContext db, CancellationToken ct)
    {
        var users = await db.Users.CountAsync(ct);
        var activeLost = await db.Reports.CountAsync(r =>
            r.Status == ReportStatus.Active && !r.IsHidden && r.ReportType == ReportType.Lost, ct);
        var activeFound = await db.Reports.CountAsync(r =>
            r.Status == ReportStatus.Active && !r.IsHidden && r.ReportType == ReportType.Found, ct);
        var resolvedReports = await db.Reports.CountAsync(r =>
            r.Status == ReportStatus.Resolved, ct);
        var hiddenReports = await db.Reports.CountAsync(r => r.IsHidden, ct);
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
            hiddenReports,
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
            .Select(u => new { u.Id, u.DisplayName, u.Role, u.CreatedAtUtc, IsStudent = u.StudentNumber != null })
            .ToListAsync(ct);
        return Results.Ok(users);
    }

    private static async Task<IResult> ReportsAsync(
        AppDbContext db, CancellationToken ct,
        string? status = null, string? reportType = null, bool? isHidden = null,
        int offset = 0, int limit = 20)
    {
        if (!ValidPaging(offset, limit)) return InvalidPaging();
        var query = db.Reports.AsNoTracking();
        if (isHidden is bool requestedVisibility)
            query = query.Where(r => r.IsHidden == requestedVisibility);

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
                r.Category, r.Title, r.LocationText, r.IsHidden, r.CreatedAtUtc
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
                c.Status, c.CreatedAtUtc, c.ReviewedAtUtc, c.DeliveredAtUtc,
                // Same Staff read boundary as /admin/reports, including hidden reports.
                // Project only titles; no additional private report content.
                LostReportTitle = c.LostReport.Title,
                FoundReportTitle = c.FoundReport.Title
            }).ToListAsync(ct);
        return Results.Ok(claims);
    }

    public sealed record CreateStudentRequest(
        string StudentNumber,
        string Email,
        string DisplayName,
        string Password);

    private static async Task<IResult> CreateStudentAsync(
        CreateStudentRequest request,
        ClaimsPrincipal principal,
        AppDbContext db,
        IConfiguration config,
        IPasswordHasher<AppUser> hasher,
        CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid actorId) ||
            !AdminAccess.IsConfiguredAdmin(actorId, config))
            return Results.Forbid();

        string number = (request.StudentNumber ?? "").Trim();
        string email = (request.Email ?? "").Trim().ToLowerInvariant();
        string name = (request.DisplayName ?? "").Trim();

        if (number.Length is < 1 or > 32 ||
            number.Any(c => c is < '0' or > '9'))
            return Results.BadRequest(new
            {
                message = "Gecersiz ogrenci numarasi."
            });

        if (!MailAddress.TryCreate(email, out var parsed) ||
            parsed.Address != email || email.Length > 254)
            return Results.BadRequest(new
            {
                message = "Gecersiz e-posta."
            });

        if (name.Length is < 2 or > 80 ||
            request.Password is null ||
            request.Password.Length is < 8 or > 128)
            return Results.BadRequest(new
            {
                message = "Ad 2-80, sifre 8-128 karakter olmali."
            });

        if (await db.Users.AnyAsync(
            u => u.Email == email || u.StudentNumber == number, ct))
            return Results.Conflict(new
            {
                message = "Hesap bilgileri zaten kullaniliyor."
            });

        var student = new AppUser
        {
            Email = email,
            DisplayName = name,
            StudentNumber = number,
            Role = UserRole.User
        };

        student.PasswordHash =
            hasher.HashPassword(student, request.Password);

        db.Users.Add(student);

        db.AdminAuditLogs.Add(new AdminAuditLog
        {
            ActorId = actorId,
            TargetUserId = student.Id,
            Action = "student_account_created",
            OldRole = UserRole.User,
            NewRole = UserRole.User
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName: "IX_Users_Email" or "IX_Users_StudentNumber"
            } ||
            (ex.InnerException is SqliteException
                { SqliteExtendedErrorCode: 2067 } sqlite &&
                (sqlite.Message.Contains("Users.Email") ||
                 sqlite.Message.Contains("Users.StudentNumber"))))
        {
            return Results.Conflict(new
            {
                message = "Hesap bilgileri zaten kullaniliyor."
            });
        }

        return Results.Json(new { student.Id },
            statusCode: StatusCodes.Status201Created);
    }

    public sealed record UpdateUserRoleRequest(UserRole Role);

    private static async Task<bool> CanAccessAsync(
        AppDbContext db, IConfiguration config, ClaimsPrincipal principal,
        UserRole minimumRole, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid actorId)) return false;
        var user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == actorId, ct);
        return user is not null &&
            AdminAccess.HasMinimumRole(actorId, user.Role, config, minimumRole);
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

        if (target.StudentNumber != null && request.Role != UserRole.User)
            return Results.Conflict(new
            {
                message = "Ogrenci hesaplarina yetkili rol atanamaz."
            });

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

    public sealed record ModerationDecisionRequest(ModerationCaseStatus Status, string? Note);

    private static async Task<IResult> ModerationQueueAsync(
        AppDbContext db, IConfiguration config, ClaimsPrincipal principal,
        CancellationToken ct, string? status = null, int offset = 0, int limit = 20)
    {
        if (!await CanAccessAsync(db, config, principal, UserRole.Moderator, ct))
            return Results.Forbid();
        if (!ValidPaging(offset, limit)) return InvalidPaging();
        var requested = ModerationCaseStatus.Pending;
        if (!string.IsNullOrWhiteSpace(status) &&
            (!Enum.TryParse(status, true, out requested) || !Enum.IsDefined(requested)))
            return Results.BadRequest(new { message = "Invalid moderation status." });

        var cases = await db.ModerationCases.AsNoTracking()
            .Where(c => c.Status == requested)
            .OrderBy(c => c.CreatedAtUtc).ThenBy(c => c.Id)
            .Skip(offset).Take(limit)
            .Select(c => new
            {
                c.Id, c.ReporterId, c.TargetType, c.TargetId, c.Reason,
                c.Status, c.CreatedAtUtc, c.ReviewedAtUtc
            }).ToListAsync(ct);
        return Results.Ok(cases);
    }

    private static async Task<IResult> ModerationDetailAsync(
        Guid id, AppDbContext db, IConfiguration config,
        ClaimsPrincipal principal, CancellationToken ct)
    {
        if (!await CanAccessAsync(db, config, principal, UserRole.Moderator, ct))
            return Results.Forbid();
        var item = await db.ModerationCases.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new
            {
                c.Id, c.ReporterId, c.TargetType, c.TargetId, c.Reason,
                c.Note, c.Status, c.ReviewerId, c.ReviewNote,
                c.CreatedAtUtc, c.ReviewedAtUtc
            }).FirstOrDefaultAsync(ct);
        return item is null ? Results.NotFound() : Results.Ok(item);
    }

    private static async Task<IResult> DecideModerationAsync(
        Guid id, ModerationDecisionRequest request, AppDbContext db,
        IConfiguration config, ClaimsPrincipal principal, CancellationToken ct)
    {
        if (!await CanAccessAsync(db, config, principal, UserRole.Moderator, ct) ||
            !CurrentUser.TryGetId(principal, out var reviewerId))
            return Results.Forbid();

        string note = request.Note?.Trim() ?? "";
        if (request.Status is not (ModerationCaseStatus.Dismissed or
                ModerationCaseStatus.Escalated) || note.Length is < 10 or > 500)
            return Results.BadRequest(new { message = "A final decision and 10-500 character note are required." });

        var current = await db.ModerationCases.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id, ct);
        if (current is null) return Results.NotFound();
        if (current.ReporterId == reviewerId) return Results.Forbid();
        // A reviewer must not judge their own item or a claim in which they
        // participated, even when the flag came from another account.
        if (current.TargetType == ModerationTargetType.Report &&
            await db.Reports.AsNoTracking().AnyAsync(r =>
                r.Id == current.TargetId && r.OwnerId == reviewerId, ct))
            return Results.Forbid();
        if (current.TargetType == ModerationTargetType.OwnershipClaim &&
            await db.OwnershipClaims.AsNoTracking().AnyAsync(c =>
                c.Id == current.TargetId &&
                (c.RequesterId == reviewerId || c.FoundReport.OwnerId == reviewerId), ct))
            return Results.Forbid();

        DateTime now = DateTime.UtcNow;
        // Single conditional SQL UPDATE: concurrent reviewers cannot overwrite
        // each other's decision or backdate the outcome.
        int affected = await db.ModerationCases
            .Where(c => c.Id == id && c.Status == ModerationCaseStatus.Pending)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(c => c.Status, request.Status)
                .SetProperty(c => c.ReviewerId, (Guid?)reviewerId)
                .SetProperty(c => c.ReviewNote, note)
                .SetProperty(c => c.ReviewedAtUtc, (DateTime?)now), ct);
        if (affected != 1)
            return Results.Conflict(new { message = "Case has already been reviewed." });

        return Results.Ok(new
        {
            id, status = request.Status, reviewerId, reviewedAtUtc = now,
            note = "Decision recorded. No item status or ownership was changed."
        });
    }

    public sealed record VisibilityChangeRequest(
        bool? Hidden, Guid? ModerationCaseId, string? Reason);

    private static async Task<IResult> SetReportVisibilityAsync(
        Guid id, VisibilityChangeRequest request,
        ClaimsPrincipal principal, AppDbContext db, IConfiguration config,
        RabbitMqReportPublisher events, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out var actorId) ||
            !await CanAccessAsync(db, config, principal, UserRole.Moderator, ct))
            return Results.Forbid();

        if (request.Hidden is null)
            return Results.BadRequest(new { message = "Explicit hidden flag required." });
        bool desired = request.Hidden.Value;
        string reason = request.Reason?.Trim() ?? "";
        if (reason.Length is < 10 or > 500)
            return Results.BadRequest(new
                { message = "Visibility action requires a 10-500 character reason." });

        // Restoring a hidden item requires Administrator privileges.
        if (!desired &&
            !await CanAccessAsync(db, config, principal, UserRole.Administrator, ct))
            return Results.Forbid();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var report = await db.Reports.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == id, ct);
        if (report is null) return Results.NotFound();
        if (report.OwnerId == actorId) return Results.Forbid();
        if (report.IsHidden == desired)
            return Results.Conflict(new { message = "Visibility already has requested value." });

        // Hiding is only possible after independent investigation and escalation.
        // Neither a user report nor an unreviewed complaint is sufficient.
        if (desired)
        {
            if (request.ModerationCaseId is not Guid caseId)
                return Results.BadRequest(new { message = "Escalated moderation case required." });

            var linkedCase = await db.ModerationCases.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == caseId &&
                    c.TargetType == ModerationTargetType.Report && c.TargetId == id &&
                    c.Status == ModerationCaseStatus.Escalated, ct);
            if (linkedCase is null)
                return Results.BadRequest(new
                    { message = "No escalated moderation case exists for this item." });
            if (linkedCase.ReporterId == actorId)
                return Results.Forbid();
        }

        // Concurrency guard ensures a second operator cannot replay a stale
        // visibility decision; audit + update are in the same transaction.
        int affected = await db.Reports
            .Where(r => r.Id == id && r.IsHidden == !desired)
            .ExecuteUpdateAsync(x => x.SetProperty(r => r.IsHidden, desired), ct);
        if (affected != 1)
            return Results.Conflict(new { message = "Report visibility changed concurrently." });

        db.ReportVisibilityAudits.Add(new ReportVisibilityAudit
        {
            ReportId = id,
            ActorId = actorId,
            ModerationCaseId = desired ? request.ModerationCaseId : null,
            WasHidden = !desired,
            IsHidden = desired,
            Reason = reason
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        // Asynchronous index sync is an optimization; DB visibility filters
        // protect search and matches even if the worker is delayed.
        await events.PublishChangedAsync(id, ct);
        return Results.Ok(new { reportId = id, isHidden = desired });
    }

    private static async Task<IResult> VisibilityAuditAsync(
        ClaimsPrincipal principal, AppDbContext db, IConfiguration config,
        CancellationToken ct, int offset = 0, int limit = 20)
    {
        if (!await CanAccessAsync(db, config, principal, UserRole.Administrator, ct))
            return Results.Forbid();
        if (!ValidPaging(offset, limit)) return InvalidPaging();

        var entries = await db.ReportVisibilityAudits.AsNoTracking()
            .OrderByDescending(a => a.OccurredAtUtc).ThenBy(a => a.Id)
            .Skip(offset).Take(limit)
            .Select(a => new
            {
                a.Id, a.ReportId, a.ActorId, a.ModerationCaseId,
                a.WasHidden, a.IsHidden, a.Reason, a.OccurredAtUtc
            }).ToListAsync(ct);
        return Results.Ok(entries);
    }

    private static bool ValidPaging(int offset, int limit) =>
        offset is >= 0 and <= 10000 && limit is >= 1 and <= 100;

    private static IResult InvalidPaging() =>
        Results.BadRequest(new { message = "offset must be 0-10000 and limit 1-100." });
}
