using KayipEsya.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Services;

/// <summary>
/// Transactional coordinate cleanup primitive for the future approved-consent
/// withdrawal workflow. Not called by draft endpoints. The caller must record
/// the authorized withdrawal in the same transaction and commit both changes.
/// </summary>
public static class PrivacyPublicationRevocationService
{
    public static Task<int> ClearOwnedCoordinatesAsync(AppDbContext db, Guid userId,
        CancellationToken ct = default)
    {
        if (userId == Guid.Empty)
            throw new ArgumentException("An authenticated owner is required.", nameof(userId));
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Coordinate revocation requires a database transaction.");

        // No status or visibility restriction: closed and hidden reports may
        // still retain coordinates. Never touch a different user's reports.
        return db.Reports.Where(r => r.OwnerId == userId &&
                (r.Latitude != null || r.Longitude != null))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(r => r.Latitude, (double?)null)
                .SetProperty(r => r.Longitude, (double?)null), ct);
    }
}
