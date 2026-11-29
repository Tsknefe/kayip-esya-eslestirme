using System.Security.Claims;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KayipEsya.Api.Endpoints;

public static class StudentApplicationAdminEndpoints
{
    public sealed record ReviewStudentApplicationRequest(
        string? Decision,
        bool IdentityVerified,
        bool ApplicantControlVerified,
        string? ReasonCode);

    public static RouteGroupBuilder
        MapStudentApplicationAdminEndpoints(
            this RouteGroupBuilder admin)
    {
        admin.MapGet(
            "/student-applications",
            ListAsync);

        admin.MapGet(
            "/student-application-decisions",
            DecisionHistoryAsync);

        admin.MapGet(
            "/student-applications/retention-preview",
            RetentionPreviewAsync);

        admin.MapPut(
            "/student-applications/{id:guid}/decision",
            ReviewAsync);

        return admin;
    }

    private static bool CanManage(
        ClaimsPrincipal principal,
        IConfiguration configuration,
        out Guid actorId)
        => CurrentUser.TryGetId(principal, out actorId) &&
           AdminAccess.IsConfiguredAdmin(actorId, configuration);

    private static async Task<IResult> ListAsync(
        AppDbContext db,
        ClaimsPrincipal principal,
        IConfiguration configuration,
        HttpContext context,
        CancellationToken ct,
        string? status = null,
        int offset = 0,
        int limit = 20)
    {
        context.Response.Headers.CacheControl = "no-store";

        if (!CanManage(principal, configuration, out _))
            return Results.Forbid();

        if (offset is < 0 or > 10000 ||
            limit is < 1 or > 100)
            return Results.BadRequest();

        var query = db.StudentApplications.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status))
        {
            StudentApplicationStatus? requested =
                status.Trim().ToLowerInvariant() switch
                {
                    "pending" => StudentApplicationStatus.Pending,
                    "approved" => StudentApplicationStatus.Approved,
                    "rejected" => StudentApplicationStatus.Rejected,
                    _ => null
                };

            if (requested is null)
                return Results.BadRequest();

            query = query.Where(a => a.Status == requested.Value);
        }

        var applications = await query
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenBy(a => a.Id)
            .Skip(offset)
            .Take(limit)
            .Select(a => new
            {
                a.Id,
                a.StudentNumber,
                a.Email,
                a.DisplayName,
                a.Status,
                a.CreatedAtUtc,
                a.ReviewedAtUtc,
                a.ReviewedByUserId,
                ReviewerDisplayName = db.Users
                    .Where(u => u.Id == a.ReviewedByUserId)
                    .Select(u => u.DisplayName)
                    .FirstOrDefault(),
                a.DecisionReasonCode,
                a.ApprovedUserId,
                a.PrivacyNoticeVersion,
                a.TermsVersion,
                a.PrivacyAcknowledgedAtUtc,
                a.TermsAcceptedAtUtc
            })
            .ToListAsync(ct);

        return Results.Ok(applications);
    }

    // Completed application rows are the authoritative decision history.
    // No duplicate applicant personal data or fabricated user IDs are needed.
    private static async Task<IResult> DecisionHistoryAsync(
        AppDbContext db,
        ClaimsPrincipal principal,
        IConfiguration configuration,
        HttpContext context,
        CancellationToken ct,
        int offset = 0,
        int limit = 20)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!CanManage(principal, configuration, out _))
            return Results.Forbid();
        if (offset is < 0 or > 10000 || limit is < 1 or > 100)
            return Results.BadRequest();

        var decisions = await db.StudentApplications.AsNoTracking()
            .Where(a => (a.Status == StudentApplicationStatus.Approved ||
                         a.Status == StudentApplicationStatus.Rejected) &&
                        a.ReviewedAtUtc != null)
            .OrderByDescending(a => a.ReviewedAtUtc)
            .ThenBy(a => a.Id)
            .Skip(offset).Take(limit)
            .Select(a => new
            {
                ApplicationId = a.Id,
                a.Status,
                a.ReviewedAtUtc,
                a.ReviewedByUserId,
                ReviewerDisplayName = db.Users
                    .Where(u => u.Id == a.ReviewedByUserId)
                    .Select(u => u.DisplayName)
                    .FirstOrDefault(),
                a.DecisionReasonCode
            })
            .ToListAsync(ct);
        return Results.Ok(decisions);
    }

    private static async Task<IResult> RetentionPreviewAsync(
        AppDbContext db,
        ClaimsPrincipal principal,
        IConfiguration configuration,
        HttpContext context,
        CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!CanManage(principal, configuration, out _))
            return Results.Forbid();
        if (!StudentApplicationRetention.TryReadPolicy(configuration, out var policy) ||
            policy is null)
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

        return Results.Ok(await StudentApplicationRetention.PreviewAsync(
            db, policy, DateTime.UtcNow, ct));
    }

    private static async Task<IResult> ReviewAsync(
        Guid id,
        ReviewStudentApplicationRequest request,
        AppDbContext db,
        ClaimsPrincipal principal,
        IConfiguration configuration,
        IWebHostEnvironment environment,
        HttpContext context,
        CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";

        if (!CanManage(
            principal, configuration, out Guid actorId))
            return Results.Forbid();

        string decision =
            (request.Decision ?? "").Trim().ToLowerInvariant();

        if (decision is not ("approve" or "reject"))
            return Results.BadRequest(new
            {
                message = "Gecersiz basvuru karari."
            });

        bool approve = decision == "approve";

        // Draft applications must never be approved in production.
        if (approve &&
            !StudentRegistrationEndpoints.DraftRegistrationEnabled(
                environment, configuration))
            return Results.StatusCode(
                StatusCodes.Status503ServiceUnavailable);

        string reason =
            (request.ReasonCode ?? "").Trim().ToLowerInvariant();

        if (approve)
        {
            // Administrative attestations, not automated
            // identity or email verification.
            if (!request.IdentityVerified ||
                !request.ApplicantControlVerified)
                return Results.BadRequest(new
                {
                    message =
                        "Ogrenci kimligi ve basvuru sahipligi dogrulanmalidir."
                });

            reason = "verified";
        }
        else if (reason is not (
            "identity_not_verified" or
            "applicant_control_not_verified" or
            "not_eligible" or
            "duplicate_account" or
            "invalid_application"))
        {
            return Results.BadRequest(new
            {
                message = "Gecerli bir ret nedeni secilmelidir."
            });
        }

        var application = await db.StudentApplications
            .SingleOrDefaultAsync(a => a.Id == id, ct);

        if (application is null)
            return Results.NotFound();

        if (application.Status != StudentApplicationStatus.Pending)
            return Results.Conflict(new
            {
                message = "Basvuru daha once sonuclandirilmis."
            });

        var now = DateTime.UtcNow;

        if (approve)
        {
            if (!StudentRegistrationEndpoints
                .HasCurrentDraftDocuments(application))
                return Results.Conflict(new
                {
                    message = "Basvuru belge surumleri guncel degil."
                });

            if (string.IsNullOrWhiteSpace(application.PasswordHash))
                return Results.Conflict(new
                {
                    message = "Basvuru hesap bilgileri eksik."
                });

            if (await db.Users.AnyAsync(
                u => u.Email == application.Email ||
                     u.StudentNumber == application.StudentNumber ||
                     u.Id == application.Id, ct))
                return Results.Conflict(new
                {
                    message = "Hesap bilgileri zaten kullaniliyor."
                });

            var student = new AppUser
            {
                Id = application.Id,
                StudentNumber = application.StudentNumber,
                Email = application.Email,
                DisplayName = application.DisplayName,
                PasswordHash = application.PasswordHash!,
                Role = UserRole.User,
                CreatedAtUtc = now
            };

            db.Users.Add(student);

            db.RegistrationLegalAcceptances.Add(new()
            {
                UserId = student.Id,
                PrivacyNoticeVersion =
                    application.PrivacyNoticeVersion,
                PrivacyNoticeSha256 =
                    application.PrivacyNoticeSha256,
                TermsVersion =
                    application.TermsVersion,
                TermsSha256 =
                    application.TermsSha256,
                PrivacyAcknowledgedAtUtc =
                    application.PrivacyAcknowledgedAtUtc,
                TermsAcceptedAtUtc =
                    application.TermsAcceptedAtUtc,
                RecordedAtUtc = now
            });

            db.AdminAuditLogs.Add(new AdminAuditLog
            {
                ActorId = actorId,
                TargetUserId = student.Id,
                Action = "student_application_approved",
                OldRole = UserRole.User,
                NewRole = UserRole.User
            });

            application.Status =
                StudentApplicationStatus.Approved;

            application.ApprovedUserId = student.Id;
        }
        else
        {
            application.Status =
                StudentApplicationStatus.Rejected;
        }

        application.ReviewedByUserId = actorId;
        application.ReviewedAtUtc = now;
        application.DecisionReasonCode = reason;

        // Retain no password hash in a completed application.
        application.PasswordHash = null;

        try
        {
            // Relational SaveChanges applies all changes atomically.
            // The application status is an EF concurrency token.
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.Conflict(new
            {
                message = "Basvuru baska bir islemde sonuclandirildi."
            });
        }
        catch (DbUpdateException ex)
            when (IsAccountConflict(ex))
        {
            return Results.Conflict(new
            {
                message = "Hesap bilgileri zaten kullaniliyor."
            });
        }

        return Results.Ok(new
        {
            application.Id,
            application.Status,
            application.ReviewedAtUtc,
            application.DecisionReasonCode,
            application.ApprovedUserId
        });
    }

    private static bool IsAccountConflict(DbUpdateException ex)
        => ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName:
                "PK_Users" or
                "IX_Users_Email" or
                "IX_Users_StudentNumber"
        }
        ||
        (ex.InnerException is SqliteException sqlite &&
         sqlite.SqliteExtendedErrorCode is 1555 or 2067 &&
         (sqlite.Message.Contains("Users.Id") ||
          sqlite.Message.Contains("Users.Email") ||
          sqlite.Message.Contains("Users.StudentNumber")));
}
