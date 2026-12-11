using System.Data.Common;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Services;

public sealed record PhotoPublicationCleanupBatchResult(
    int Selected,
    int Completed,
    int AlreadyCompleted,
    int NotRecorded,
    int Failed,
    int NextOffset);

/// <summary>
/// Bounded standalone cleanup runner. Only matching durable revoked
/// publication records are eligible. No automatic runtime activation.
/// </summary>
public sealed class PhotoPublicationCleanupBatch(
    Func<AppDbContext> createContext,
    PhotoPublicationCleanupService cleanup,
    TimeProvider clock)
{
    public async Task<PhotoPublicationCleanupBatchResult> RunAsync(
        int batchSize = 64,
        int offset = 0,
        CancellationToken ct = default)
    {
        if (batchSize is < 1 or > 256)
            throw new ArgumentOutOfRangeException(nameof(batchSize));

        if (offset < 0)
            throw new ArgumentOutOfRangeException(nameof(offset));

        if (System.Transactions.Transaction.Current is not null)
            throw new InvalidOperationException(
                "Ambient transaction is not allowed.");

        ct.ThrowIfCancellationRequested();

        var now = clock.GetUtcNow().UtcDateTime;

        await using var scan = createContext();

        if (scan.Database.CurrentTransaction is not null ||
            scan.ChangeTracker.HasChanges())
        {
            throw new InvalidOperationException(
                "A fresh independent context is required.");
        }

        var pending = await (
            from marker in scan.PrivacyPhotoRevocations.AsNoTracking()
            join publication in scan.PrivacyPhotoPublications.AsNoTracking()
                on new { marker.ReportId, marker.GenerationId }
                equals new { publication.ReportId, publication.GenerationId }
            where marker.CleanupCompletedAtUtc == null &&
                  marker.RevokedAtUtc <= now &&
                  publication.State == PrivacyPhotoPublicationState.Revoked &&
                  publication.RevokedAtUtc == marker.RevokedAtUtc
            orderby marker.RevokedAtUtc,
                    marker.ReportId,
                    marker.GenerationId
            select new
            {
                marker.ReportId,
                marker.GenerationId
            })
            .Skip(offset)
            .Take(batchSize)
            .ToListAsync(ct);

        int completed = 0;
        int alreadyCompleted = 0;
        int notRecorded = 0;
        int failed = 0;

        foreach (var item in pending)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                await using var db = createContext();

                var result = await cleanup.CleanupAsync(
                    db,
                    item.ReportId,
                    item.GenerationId,
                    clock.GetUtcNow().UtcDateTime,
                    ct);

                switch (result)
                {
                    case PhotoPublicationCleanupResult.Completed:
                        completed++;
                        break;

                    case PhotoPublicationCleanupResult.AlreadyCompleted:
                        alreadyCompleted++;
                        break;

                    case PhotoPublicationCleanupResult.NotRecorded:
                        notRecorded++;
                        break;

                    default:
                        throw new InvalidOperationException(
                            "Unknown cleanup result.");
                }
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException
                    or DbException or DbUpdateException)
            {
                ct.ThrowIfCancellationRequested();

                // Keep the durable marker pending for a later retry.
                // Do not emit private filesystem paths.
                failed++;
            }
        }

        // Move past failed entries within this sweep so a persistent
        // storage error does not permanently block subsequent entries.
        // Reset at the end of a sweep. Concurrent changes may require
        // another sweep; this is not a durable distributed cursor.
        int nextOffset = pending.Count < batchSize
            ? 0
            : checked(offset + failed);

        return new PhotoPublicationCleanupBatchResult(
            pending.Count,
            completed,
            alreadyCompleted,
            notRecorded,
            failed,
            nextOffset);
    }
}
