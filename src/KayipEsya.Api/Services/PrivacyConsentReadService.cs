using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Services;

// Read-only evidence projection. Never use these draft records to authorize processing.
public static class PrivacyConsentReadService
{
    public sealed record PurposeState(PrivacyConsentPurpose Purpose, int Revision,
        PrivacyConsentAction? LastAction, string? DocumentVersion,
        string? DocumentSha256, DateTime? RecordedAtUtc);

    public sealed record HistoryItem(int Revision, PrivacyConsentAction Action,
        string DocumentVersion, string DocumentSha256, DateTime RecordedAtUtc);

    public sealed record HistoryPage(IReadOnlyList<HistoryItem> Items, int? NextBeforeRevision);

    public static async Task<IReadOnlyList<PurposeState>> ReadStatesAsync(AppDbContext db,
        Guid userId, CancellationToken ct = default)
    {
        var states = new List<PurposeState>();
        foreach (var document in PrivacyConsentDraftCatalogue.Documents)
        {
            var purpose = document.Purpose;
            var latest = await db.PrivacyConsentEvents.AsNoTracking()
                .Where(x => x.UserId == userId && x.Purpose == purpose)
                .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
            states.Add(latest is null
                ? new(purpose, 0, null, null, null, null)
                : new(purpose, latest.Revision, latest.Action, latest.DocumentVersion,
                    latest.DocumentSha256, DateTime.SpecifyKind(latest.RecordedAtUtc, DateTimeKind.Utc)));
        }
        return states;
    }

    public static async Task<HistoryPage> ReadHistoryAsync(AppDbContext db, Guid userId,
        PrivacyConsentPurpose purpose, int? beforeRevision, CancellationToken ct = default)
    {
        if (!Enum.IsDefined(purpose) || beforeRevision is <= 0)
            throw new ArgumentOutOfRangeException(nameof(purpose));
        var query = db.PrivacyConsentEvents.AsNoTracking()
            .Where(x => x.UserId == userId && x.Purpose == purpose);
        if (beforeRevision.HasValue)
            query = query.Where(x => x.Revision < beforeRevision.Value);
        var rows = await query.OrderByDescending(x => x.Revision).Take(51).ToListAsync(ct);
        var items = rows.Take(50).Select(x => new HistoryItem(x.Revision, x.Action,
            x.DocumentVersion, x.DocumentSha256,
            DateTime.SpecifyKind(x.RecordedAtUtc, DateTimeKind.Utc))).ToArray();
        return new(items, rows.Count > 50 ? items[^1].Revision : null);
    }
}
