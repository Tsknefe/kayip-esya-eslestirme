namespace KayipEsya.Api.Services;

/// <summary>
/// Staged storage primitive for immutable publication artifacts.
/// Does not authorize publication, expose HTTP routes, or activate cleanup.
/// Generation identifiers must be allocated by a future authoritative
/// publication protocol and must never be reused.
/// </summary>
public sealed class PhotoPublicationArtifactStorage(PhotoStorage original)
{
    public string FullPath(Guid reportId, Guid generationId)
    {
        if (reportId == Guid.Empty)
            throw new ArgumentException("Report required.", nameof(reportId));

        if (generationId == Guid.Empty)
            throw new ArgumentException("Generation required.", nameof(generationId));

        string root = Path.GetDirectoryName(original.FullPath(reportId))!;

        return Path.Combine(
            root,
            "publications",
            $"{reportId:N}.{generationId:N}.jpg");
    }

    public async Task CreateAsync(
        Guid reportId,
        Guid generationId,
        ReadOnlyMemory<byte> jpeg,
        CancellationToken ct = default)
    {
        string destination = FullPath(reportId, generationId);

        ct.ThrowIfCancellationRequested();

        if (jpeg.Length < 4 ||
            jpeg.Length > PhotoStorage.MaxUploadBytes ||
            jpeg.Span[0] != 0xff ||
            jpeg.Span[1] != 0xd8 ||
            jpeg.Span[^2] != 0xff ||
            jpeg.Span[^1] != 0xd9)
        {
            throw new ArgumentException(
                "Expected bounded JPEG artifact.", nameof(jpeg));
        }

        string directory = Path.GetDirectoryName(destination)!;

        Directory.CreateDirectory(directory);

        string temporary = Path.Combine(
            directory, $"{Guid.NewGuid():N}.tmp");

        bool temporaryCreated = false;

        try
        {
            await using (var stream = new FileStream(
                temporary,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                81920,
                useAsync: true))
            {
                temporaryCreated = true;

                await stream.WriteAsync(jpeg, ct);
                await stream.FlushAsync(ct);
            }

            ct.ThrowIfCancellationRequested();

            // Never replace an existing publication generation.
            File.Move(temporary, destination, overwrite: false);

            temporaryCreated = false;
        }
        finally
        {
            if (temporaryCreated)
                File.Delete(temporary);
        }
    }
}