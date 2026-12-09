using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KayipEsya.Api.Services;

// Only synthetic draft evidence. No processing permission is inferred from this history.
// A unique (user, purpose, revision) index is the atomic compare-and-append guard across processes.
public static class PrivacyConsentWriteService
{
    public enum ResultStatus { Ok, Conflict, Busy }
    public sealed record Outcome(ResultStatus Status, bool Changed = false, int Revision = 0,
        PrivacyConsentAction? Action = null);

    public static async Task<Outcome> RecordAsync(AppDbContext db, Guid userId,
        PrivacyConsentPurpose purpose, PrivacyConsentAction action, int expectedRevision,
        string? version, string? sha256, TimeProvider clock, CancellationToken ct = default)
    {
        if (userId == Guid.Empty || !Enum.IsDefined(purpose) || !Enum.IsDefined(action) || expectedRevision < 0)
            throw new ArgumentException("Invalid consent event request.");
        var document = PrivacyConsentDraftCatalogue.Documents.Single(x => x.Purpose == purpose);
        if (action == PrivacyConsentAction.Grant &&
            (!string.Equals(version, document.Version, StringComparison.Ordinal) ||
             !string.Equals(sha256, document.Sha256, StringComparison.Ordinal)))
            return new(ResultStatus.Conflict);

        PrivacyConsentEvent? latest;
        try
        {
            latest = await db.PrivacyConsentEvents.AsNoTracking()
                .Where(x => x.UserId == userId && x.Purpose == purpose)
                .OrderByDescending(x => x.Revision).FirstOrDefaultAsync(ct);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6)
        {
            return new(ResultStatus.Busy);
        }
        int revision = latest?.Revision ?? 0;
        if (revision != expectedRevision || revision == int.MaxValue)
            return new(ResultStatus.Conflict);

        if (action == PrivacyConsentAction.Withdraw &&
            latest?.Action != PrivacyConsentAction.Grant)
            return new(ResultStatus.Ok, false, revision, latest?.Action);

        if (action == PrivacyConsentAction.Grant && latest?.Action == PrivacyConsentAction.Grant &&
            latest.DocumentVersion == document.Version && latest.DocumentSha256 == document.Sha256)
            return new(ResultStatus.Ok, false, revision, latest.Action);

        // Withdrawal references the previous grant, not the current catalogue or client evidence.
        var row = PrivacyConsentEvent.Record(userId, purpose, action, revision + 1,
            action == PrivacyConsentAction.Withdraw ? latest!.DocumentVersion : document.Version,
            action == PrivacyConsentAction.Withdraw ? latest!.DocumentSha256 : document.Sha256,
            clock.GetUtcNow().UtcDateTime);
        db.PrivacyConsentEvents.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
            return new(ResultStatus.Ok, true, row.Revision, row.Action);
        }
        catch (DbUpdateException ex) when (IsRevisionCollision(ex))
        {
            db.Entry(row).State = EntityState.Detached;
            return new(ResultStatus.Conflict);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: 5 or 6 })
        {
            db.Entry(row).State = EntityState.Detached;
            return new(ResultStatus.Busy);
        }
    }

    private static bool IsRevisionCollision(DbUpdateException ex) =>
        ex.InnerException is PostgresException pg &&
            pg.SqlState == PostgresErrorCodes.UniqueViolation &&
            pg.ConstraintName == "IX_PrivacyConsentEvents_UserId_Purpose_Revision"
        || ex.InnerException is SqliteException sqlite &&
            sqlite.SqliteExtendedErrorCode == 2067 &&
            sqlite.Message.Contains("PrivacyConsentEvents.UserId, PrivacyConsentEvents.Purpose, PrivacyConsentEvents.Revision",
                StringComparison.Ordinal);
}
