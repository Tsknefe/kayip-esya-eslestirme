using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Services;

/// <summary>
/// Standalone persistence primitives for future approved publication.
/// Not an authorization service and not exposed to endpoints.
/// Use a dedicated context and caller-owned transaction.
/// The caller must roll back on any failure.
/// </summary>
public static class PrivacyPhotoPublicationService
{
    public static async Task StageAsync(
        AppDbContext db,
        PrivacyPhotoPublication publication,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(publication);

        RequireTransaction(db);

        if (publication.State != PrivacyPhotoPublicationState.Staged)
            throw new InvalidOperationException("Expected staged publication.");

        bool ownsReport = await db.Reports.AsNoTracking()
            .AnyAsync(x =>
                x.Id == publication.ReportId &&
                x.OwnerId == publication.OwnerId, ct);

        if (!ownsReport)
            throw new InvalidOperationException("Report ownership mismatch.");

        bool revoked = await db.PrivacyPhotoRevocations.AsNoTracking()
            .AnyAsync(x =>
                x.GenerationId == publication.GenerationId, ct);

        if (revoked)
            throw new InvalidOperationException(
                "Revoked generation cannot be reused.");

        db.PrivacyPhotoPublications.Add(publication);

        await db.SaveChangesAsync(ct);
    }

    public static async Task<bool> RevokeAsync(
        AppDbContext db,
        Guid ownerId,
        Guid reportId,
        Guid generationId,
        DateTime revokedAtUtc,
        CancellationToken ct = default)
    {
        RequireTransaction(db);

        if (ownerId == Guid.Empty ||
            reportId == Guid.Empty ||
            generationId == Guid.Empty)
        {
            throw new ArgumentException(
                "Owner, report and generation are required.");
        }

        if (revokedAtUtc.Kind != DateTimeKind.Utc ||
            revokedAtUtc == DateTime.MinValue)
        {
            throw new ArgumentException("UTC timestamp required.");
        }

        var publication = await db.PrivacyPhotoPublications
            .SingleOrDefaultAsync(x =>
                x.ReportId == reportId &&
                x.GenerationId == generationId &&
                x.OwnerId == ownerId &&
                db.Reports.Any(r =>
                    r.Id == reportId && r.OwnerId == ownerId), ct);

        if (publication is null)
            return false;

        var marker = await db.PrivacyPhotoRevocations
            .AsNoTracking()
            .SingleOrDefaultAsync(x =>
                x.ReportId == reportId &&
                x.GenerationId == generationId, ct);

        if (publication.State == PrivacyPhotoPublicationState.Revoked)
        {
            if (marker is null ||
                marker.RevokedAtUtc != publication.RevokedAtUtc)
            {
                throw new InvalidOperationException(
                    "Revoked publication has inconsistent durable evidence.");
            }

            return false;
        }

        if (marker is not null)
        {
            throw new InvalidOperationException(
                "Publication has an existing revocation marker.");
        }

        publication.Revoke(revokedAtUtc);

        db.PrivacyPhotoRevocations.Add(
            PrivacyPhotoRevocation.Record(
                reportId, generationId, revokedAtUtc));

        // State transition and marker insertion share one SaveChanges
        // and the caller's database transaction. No filesystem mutation.
        await db.SaveChangesAsync(ct);

        return true;
    }

    private static void RequireTransaction(AppDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);

        if (db.Database.CurrentTransaction is null ||
            System.Transactions.Transaction.Current is not null)
        {
            throw new InvalidOperationException(
                "Explicit database transaction required.");
        }

        if (db.ChangeTracker.HasChanges() ||
            db.ChangeTracker.Entries<PrivacyPhotoPublication>().Any() ||
            db.ChangeTracker.Entries<PrivacyPhotoRevocation>().Any())
        {
            throw new InvalidOperationException(
                "Use a fresh context without pending tracked changes.");
        }
    }
}
