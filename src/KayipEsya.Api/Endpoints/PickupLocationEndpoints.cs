using System.Security.Claims;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Endpoints;

public static class PickupLocationEndpoints
{
    public sealed record CreatePickupLocationRequest(
        string? Name,
        string? BuildingName,
        string? FloorDescription,
        string? PublicDirections,
        string? OpeningHours,
        double? Latitude,
        double? Longitude);

    public static IEndpointRouteBuilder MapPickupLocationEndpoints(
        this IEndpointRouteBuilder app)
    {
        var catalog = app.MapGroup("/api/v1/pickup-locations")
            .WithTags("Pickup Locations")
            .RequireAuthorization();

        catalog.MapGet("/", ListAsync);

        var admin = app.MapGroup("/api/v1/admin/pickup-locations")
            .WithTags("Pickup Location Administration")
            .RequireAuthorization();

        admin.MapPost("/", CreateAsync);
        admin.MapPut("/{id:guid}/approve", ApproveAsync);
        admin.MapPut("/{id:guid}/deactivate", DeactivateAsync);
        admin.MapGet("/{id:guid}/staff", ListStaffAsync);
        admin.MapPut("/{id:guid}/staff/{userId:guid}", AssignStaffAsync);
        admin.MapDelete("/{id:guid}/staff/{userId:guid}", RevokeStaffAsync);

        return app;
    }

    private static async Task<IResult> ListStaffAsync(
        Guid id,
        ClaimsPrincipal principal,
        AppDbContext db,
        IConfiguration configuration,
        CancellationToken ct)
    {
        if (!await IsAdministratorAsync(
                principal, db, configuration, ct))
            return Results.Forbid();

        bool locationExists = await db.PickupLocations
            .AsNoTracking()
            .AnyAsync(x => x.Id == id, ct);

        if (!locationExists)
            return Results.NotFound();

        // Administrator-only: never publish staff identifiers
        // through the public pickup-location catalog.
        var assignments = await db.PickupLocationStaff
            .AsNoTracking()
            .Where(x => x.PickupLocationId == id)
            .OrderBy(x => x.UserId)
            .Select(x => new
            {
                x.UserId,
                x.IsActive,
                x.AssignedAtUtc,
                x.AssignedByUserId
            })
            .Take(200)
            .ToListAsync(ct);

        return Results.Ok(assignments);
    }

    private static async Task<IResult> AssignStaffAsync(
        Guid id,
        Guid userId,
        ClaimsPrincipal principal,
        AppDbContext db,
        IConfiguration configuration,
        CancellationToken ct)
    {
        if (!await IsAdministratorAsync(
                principal, db, configuration, ct))
            return Results.Forbid();

        if (!CurrentUser.TryGetId(principal, out Guid actorId))
            return Results.Forbid();

        if (id == Guid.Empty || userId == Guid.Empty)
            return Results.BadRequest();

        var location = await db.PickupLocations
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (location is null)
            return Results.NotFound();

        if (!PickupLocationRules.CanDisplayOnMap(location))
            return Results.Conflict(new
            {
                message = "Yalnizca aktif ve onayli noktalara gorevli atanabilir."
            });

        // A client-supplied role or stale JWT role is never accepted.
        var staff = await db.Users
            .AsNoTracking()
            .Where(x => x.Id == userId)
            .Select(x => new { x.Id, x.Role })
            .FirstOrDefaultAsync(ct);

        if (staff is null)
            return Results.NotFound();

        if (!Enum.IsDefined(staff.Role) ||
            staff.Role < UserRole.Staff)
            return Results.BadRequest(new
            {
                message = "Kullanicinin veritabaninda Staff veya ustu rolu olmali."
            });

        var existing = await db.PickupLocationStaff
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.PickupLocationId == id &&
                x.UserId == userId, ct);

        if (existing is not null)
        {
            if (existing.IsActive)
                return Results.Conflict(new
                {
                    message = "Bu kullanici zaten gorevli."
                });

            // A revoked assignment can only be reactivated
            // through a new privileged administrator request.
            // State change and audit insert must succeed together.
            await using var reactivationTx =
                await db.Database.BeginTransactionAsync(ct);

            int reactivated = await db.PickupLocationStaff
                .Where(x =>
                    x.Id == existing.Id &&
                    !x.IsActive)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.IsActive, true)
                    .SetProperty(x => x.AssignedByUserId, actorId)
                    .SetProperty(x => x.AssignedAtUtc, DateTime.UtcNow),
                    ct);

            if (reactivated != 1)
                return Results.Conflict(new
                {
                    message = "Atama durumu eszamanli degisti."
                });

            AddAudit(
                db,
                actorId,
                id,
                PickupLocationAuditAction.StaffReactivated,
                userId);

            await db.SaveChangesAsync(ct);
            await reactivationTx.CommitAsync(ct);

            return Results.Ok(new
            {
                pickupLocationId = id,
                userId,
                isActive = true,
                reactivated = true
            });
        }

        var assignment = new PickupLocationStaff
        {
            PickupLocationId = id,
            UserId = userId,
            AssignedByUserId = actorId,
            IsActive = true
        };

        db.PickupLocationStaff.Add(assignment);

        // EF Core writes assignment and audit in one SaveChanges
        // transaction. Neither record may survive alone.
        AddAudit(
            db,
            actorId,
            id,
            PickupLocationAuditAction.StaffAssigned,
            userId);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Do not mistake an audit persistence failure for
            // a duplicate staff assignment.
            bool duplicate = await db.PickupLocationStaff
                .AsNoTracking()
                .AnyAsync(x =>
                    x.PickupLocationId == id &&
                    x.UserId == userId, ct);

            if (!duplicate)
                throw;

            return Results.Conflict(new
            {
                message = "Bu kullanici icin gorevli atamasi zaten mevcut."
            });
        }

        return Results.Json(new
        {
            assignment.Id,
            pickupLocationId = id,
            userId,
            assignment.IsActive
        }, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> RevokeStaffAsync(
        Guid id,
        Guid userId,
        ClaimsPrincipal principal,
        AppDbContext db,
        IConfiguration configuration,
        CancellationToken ct)
    {
        if (!await IsAdministratorAsync(
                principal, db, configuration, ct))
            return Results.Forbid();

        if (!CurrentUser.TryGetId(principal, out Guid actorId))
            return Results.Forbid();

        if (id == Guid.Empty || userId == Guid.Empty)
            return Results.BadRequest();

        // Revocation remains possible even if the pickup point
        // has already been deactivated.
        await using var auditTx =
            await db.Database.BeginTransactionAsync(ct);

        int changed = await db.PickupLocationStaff
            .Where(x =>
                x.PickupLocationId == id &&
                x.UserId == userId &&
                x.IsActive)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.IsActive, false), ct);

        if (changed != 1)
        {
            bool exists = await db.PickupLocationStaff
                .AsNoTracking()
                .AnyAsync(x =>
                    x.PickupLocationId == id &&
                    x.UserId == userId, ct);

            return exists
                ? Results.Conflict(new
                {
                    message = "Gorevli yetkisi zaten iptal edilmis."
                })
                : Results.NotFound();
        }

        AddAudit(
            db,
            actorId,
            id,
            PickupLocationAuditAction.StaffRevoked,
            userId);

        await db.SaveChangesAsync(ct);
        await auditTx.CommitAsync(ct);

        return Results.Ok(new
        {
            pickupLocationId = id,
            userId,
            isActive = false,
            message = "Gorevli yetkisi iptal edildi."
        });
    }

    private static async Task<bool> IsAdministratorAsync(
        ClaimsPrincipal principal,
        AppDbContext db,
        IConfiguration configuration,
        CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid actorId))
            return false;

        // Stored roles are rechecked for every privileged action.
        var actor = await db.Users.AsNoTracking()
            .Where(x => x.Id == actorId)
            .Select(x => new { x.Role })
            .FirstOrDefaultAsync(ct);

        return actor is not null &&
            AdminAccess.HasMinimumRole(
                actorId,
                actor.Role,
                configuration,
                UserRole.Administrator);
    }

    private static async Task<IResult> ApproveAsync(
        Guid id,
        ClaimsPrincipal principal,
        AppDbContext db,
        IConfiguration configuration,
        CancellationToken ct)
    {
        if (!await IsAdministratorAsync(
                principal, db, configuration, ct))
            return Results.Forbid();

        if (!CurrentUser.TryGetId(principal, out Guid actorId))
            return Results.Forbid();

        var location = await db.PickupLocations.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, ct);

        if (location is null)
            return Results.NotFound();

        // Never publish incomplete or invalid coordinates.
        if (!PickupLocationRules.IsConfigured(location))
            return Results.Conflict(new
            {
                message = "Teslim noktasi bilgileri gecersiz."
            });

        if (location.IsVerified && location.IsActive)
            return Results.Conflict(new
            {
                message = "Teslim noktasi zaten yayinda."
            });

        // Conditional update prevents overwriting another administrator's
        // concurrent publication change.
        // ExecuteUpdate does not save a tracked audit entry.
        // Both changes therefore require one explicit transaction.
        await using var auditTx =
            await db.Database.BeginTransactionAsync(ct);

        int changed = await db.PickupLocations
            .Where(x => x.Id == id &&
                x.IsVerified == location.IsVerified &&
                x.IsActive == location.IsActive)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.IsVerified, true)
                .SetProperty(x => x.IsActive, true), ct);

        if (changed != 1)
            return Results.Conflict(new
            {
                message = "Teslim noktasi durumu eszamanli degisti."
            });

        AddAudit(
            db,
            actorId,
            id,
            PickupLocationAuditAction.Approved);

        await db.SaveChangesAsync(ct);
        await auditTx.CommitAsync(ct);

        return Results.Ok(new
        {
            id,
            isVerified = true,
            isActive = true,
            message = "Teslim noktasi yayina alindi."
        });
    }

    private static async Task<IResult> DeactivateAsync(
        Guid id,
        ClaimsPrincipal principal,
        AppDbContext db,
        IConfiguration configuration,
        CancellationToken ct)
    {
        if (!await IsAdministratorAsync(
                principal, db, configuration, ct))
            return Results.Forbid();

        if (!CurrentUser.TryGetId(principal, out Guid actorId))
            return Results.Forbid();

        var exists = await db.PickupLocations.AsNoTracking()
            .AnyAsync(x => x.Id == id, ct);

        if (!exists)
            return Results.NotFound();

        await using var auditTx =
            await db.Database.BeginTransactionAsync(ct);

        int changed = await db.PickupLocations
            .Where(x => x.Id == id && x.IsActive)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.IsActive, false), ct);

        if (changed != 1)
            return Results.Conflict(new
            {
                message = "Teslim noktasi zaten pasif veya durumu degisti."
            });

        // Verification is retained; publication is disabled.
        AddAudit(
            db,
            actorId,
            id,
            PickupLocationAuditAction.Deactivated);

        await db.SaveChangesAsync(ct);
        await auditTx.CommitAsync(ct);

        return Results.Ok(new
        {
            id,
            isActive = false,
            message = "Teslim noktasi yayindan kaldirildi."
        });
    }

    private static void AddAudit(
        AppDbContext db,
        Guid actorId,
        Guid pickupLocationId,
        PickupLocationAuditAction action,
        Guid? targetUserId = null)
    {
        var entry = new PickupLocationAuditLog
        {
            ActorId = actorId,
            PickupLocationId = pickupLocationId,
            TargetUserId = targetUserId,
            Action = action,
            OccurredAtUtc = DateTime.UtcNow
        };

        if (!PickupLocationAuditRules.IsWellFormed(entry))
            throw new InvalidOperationException(
                "Invalid pickup location audit entry.");

        db.PickupLocationAuditLogs.Add(entry);
    }

    private static async Task<IResult> ListAsync(
        AppDbContext db,
        CancellationToken ct)
    {
        // Only approved locations are considered for publication.
        // No staff identities or internal custody records are returned.
        var candidates = await db.PickupLocations
            .AsNoTracking()
            .Where(x => x.IsVerified && x.IsActive)
            .OrderBy(x => x.BuildingName)
            .ThenBy(x => x.Name)
            .ThenBy(x => x.Id)
            .Take(200)
            .ToListAsync(ct);

        var results = candidates
            .Where(x => PickupLocationRules.CanDisplayOnMap(x))
            .Select(x => new
            {
                x.Id,
                x.Name,
                x.BuildingName,
                x.FloorDescription,
                x.PublicDirections,
                x.OpeningHours,
                x.Latitude,
                x.Longitude
            })
            .ToArray();

        return Results.Ok(results);
    }

    private static async Task<IResult> CreateAsync(
        CreatePickupLocationRequest request,
        ClaimsPrincipal principal,
        AppDbContext db,
        IConfiguration configuration,
        CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid actorId))
            return Results.Forbid();

        // Authorization comes from the current database role,
        // not from a potentially stale JWT role claim.
        var actor = await db.Users.AsNoTracking()
            .Where(x => x.Id == actorId)
            .Select(x => new { x.Role })
            .FirstOrDefaultAsync(ct);

        if (actor is null ||
            !AdminAccess.HasMinimumRole(
                actorId,
                actor.Role,
                configuration,
                UserRole.Administrator))
            return Results.Forbid();

        if (request.Latitude is not double latitude ||
            request.Longitude is not double longitude)
            return Results.BadRequest(new
            {
                message = "Konum koordinatlari zorunludur."
            });

        static bool HasControlChars(string? value) =>
            value is not null && value.Any(char.IsControl);

        if (HasControlChars(request.Name) ||
            HasControlChars(request.BuildingName) ||
            HasControlChars(request.FloorDescription) ||
            HasControlChars(request.PublicDirections) ||
            HasControlChars(request.OpeningHours))
            return Results.BadRequest(new
            {
                message = "Gecersiz kontrol karakteri."
            });

        var location = new PickupLocation
        {
            Name = request.Name?.Trim() ?? "",
            BuildingName = request.BuildingName?.Trim() ?? "",
            FloorDescription = request.FloorDescription?.Trim(),
            PublicDirections = request.PublicDirections?.Trim(),
            OpeningHours = request.OpeningHours?.Trim(),
            Latitude = latitude,
            Longitude = longitude,

            // Never grant publication through a create request.
            IsVerified = false,
            IsActive = false
        };

        if (!PickupLocationRules.IsConfigured(location))
            return Results.BadRequest(new
            {
                message = "Teslim noktasi bilgileri gecersiz."
            });

        db.PickupLocations.Add(location);

        // Both rows are inserted by the same EF Core SaveChanges
        // transaction. A failed audit insert rolls back creation.
        AddAudit(
            db,
            actorId,
            location.Id,
            PickupLocationAuditAction.Created);

        await db.SaveChangesAsync(ct);

        return Results.Json(new
        {
            location.Id,
            location.Name,
            location.BuildingName,
            location.IsVerified,
            location.IsActive,
            message = "Teslim noktasi olusturuldu; onay bekliyor."
        }, statusCode: StatusCodes.Status201Created);
    }
}