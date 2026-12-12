using KayipEsya.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Services;

public enum PhotoPublicationCleanupResult
{
    NotRecorded,
    AlreadyCompleted,
    Completed
}

/// <summary>
/// Staged cleanup primitive. Requires an existing durable revocation marker.
/// Not registered as a hosted worker and not exposed through HTTP.
/// Use a fresh context, outside any caller transaction.
/// </summary>
public sealed class PhotoPublicationCleanupService(
    PhotoPublicationArtifactStorage artifacts)
{
    public async Task<PhotoPublicationCleanupResult> CleanupAsync(
        AppDbContext db,
        Guid reportId,
        Guid generationId,
        DateTime completedAtUtc,
        CancellationToken ct = default)
    {
        string path = artifacts.FullPath(reportId, generationId);

        if (completedAtUtc.Kind != DateTimeKind.Utc ||
            completedAtUtc == DateTime.MinValue)
        {
            throw new ArgumentException(
                "UTC completion timestamp required.",
                nameof(completedAtUtc));
        }

        if (db.Database.CurrentTransaction is not null ||
            System.Transactions.Transaction.Current is not null)
        {
            throw new InvalidOperationException(
                "Cleanup requires committed revocation evidence.");
        }

        var marker = await db.PrivacyPhotoRevocations
            .AsNoTracking()
            .SingleOrDefaultAsync(x =>
                x.ReportId == reportId &&
                x.GenerationId == generationId, ct);

        if (marker is null)
            return PhotoPublicationCleanupResult.NotRecorded;

        if (marker.CleanupCompletedAtUtc.HasValue)
            return PhotoPublicationCleanupResult.AlreadyCompleted;

        if (completedAtUtc < marker.RevokedAtUtc)
            throw new ArgumentOutOfRangeException(nameof(completedAtUtc));

        ct.ThrowIfCancellationRequested();

        string directory = Path.GetDirectoryName(path)!;

        // A missing or inaccessible storage directory is not evidence
        // that an artifact was successfully removed.
        RequireStorageDirectory(directory);

        if (ArtifactExists(path))
            File.Delete(path);

        RequireStorageDirectory(directory);

        if (ArtifactExists(path))
            throw new IOException("Revoked artifact remains present.");

        // Cancellation or failure here leaves the marker pending.
        // A later invocation can retry safely.
        ct.ThrowIfCancellationRequested();

        int changed = await db.PrivacyPhotoRevocations
            .Where(x =>
                x.ReportId == reportId &&
                x.GenerationId == generationId &&
                x.RevokedAtUtc == marker.RevokedAtUtc &&
                x.CleanupCompletedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(
                    x => x.CleanupCompletedAtUtc,
                    (DateTime?)completedAtUtc), ct);

        if (changed == 1)
            return PhotoPublicationCleanupResult.Completed;

        bool completed = await db.PrivacyPhotoRevocations
            .AsNoTracking()
            .AnyAsync(x =>
                x.ReportId == reportId &&
                x.GenerationId == generationId &&
                x.RevokedAtUtc == marker.RevokedAtUtc &&
                x.CleanupCompletedAtUtc != null, ct);

        if (completed)
            return PhotoPublicationCleanupResult.AlreadyCompleted;

        throw new InvalidOperationException(
            "Revocation marker changed during cleanup.");
    }

    private static void RequireStorageDirectory(string path)
    {
        for (DirectoryInfo? current = new(path);
             current is not null;
             current = current.Parent)
        {
            var attributes = File.GetAttributes(current.FullName);

            if ((attributes & FileAttributes.Directory) == 0 ||
                (attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException(
                    "Unexpected publication storage directory.");
            }
        }
    }

    private static bool ArtifactExists(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);

            if ((attributes & (FileAttributes.Directory |
                FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            {
                throw new IOException(
                    "Unexpected publication artifact type.");
            }

            return true;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }
}
