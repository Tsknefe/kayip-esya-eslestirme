using System.Collections.Concurrent;
using System.Security.Cryptography;
using SkiaSharp;

namespace KayipEsya.Api.Services;

public sealed record PhotoMaskRectangle(double X, double Y, double Width, double Height);

/// <summary>
/// Private original, private masked draft, and explicitly approved shared copy
/// are different files. All paths derive only from a server-trusted GUID.
/// Sharing is OFF until PublishIfUnchangedAsync succeeds.
/// </summary>
public sealed class PhotoShareService(PhotoStorage original)
{
    private const int MaxRegions = 24;
    private const long MaxPixels = 12_000_000;
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> Locks = new();
    private static readonly ConcurrentDictionary<Guid, long> Revisions = new();

    private static SemaphoreSlim Gate(Guid id) =>
        Locks.GetOrAdd(id, static _ => new SemaphoreSlim(1, 1));

    private string PathFor(Guid id, string suffix)
    {
        string directory = Path.GetDirectoryName(original.FullPath(id))!;
        return Path.Combine(directory, id.ToString("N") + suffix);
    }
    private string Draft(Guid id) => PathFor(id, ".share-draft.jpg");
    private string Shared(Guid id) => PathFor(id, ".shared.jpg");

    public static bool ValidRegions(IReadOnlyList<PhotoMaskRectangle>? regions)
    {
        if (regions is null || regions.Count > MaxRegions) return false;
        foreach (var r in regions)
        {
            if (!double.IsFinite(r.X) || !double.IsFinite(r.Y) ||
                !double.IsFinite(r.Width) || !double.IsFinite(r.Height) ||
                r.X < 0 || r.Y < 0 || r.Width <= 0 || r.Height <= 0 ||
                r.X >= 1 || r.Y >= 1 || r.X + r.Width > 1.0000001 ||
                r.Y + r.Height > 1.0000001) return false;
        }
        return true;
    }

    public async Task<(int Width, int Height, int MaskedAreas)> PrepareAsync(
        Guid id, IReadOnlyList<PhotoMaskRectangle> regions, CancellationToken ct)
    {
        if (!ValidRegions(regions))
            throw new ArgumentException("Invalid redaction rectangles.", nameof(regions));
        var gate = Gate(id);
        await gate.WaitAsync(ct);
        try
        {
            // Editing REVOKES any prior publication before reading or writing.
            Revisions.AddOrUpdate(id, 1L, static (_, old) => old + 1);
            if (File.Exists(Shared(id))) File.Delete(Shared(id));
            if (File.Exists(Draft(id))) File.Delete(Draft(id));

            string privatePath = original.FullPath(id);
            if (!File.Exists(privatePath)) throw new FileNotFoundException("Photo missing.");
            if (new FileInfo(privatePath).Length > PhotoStorage.MaxUploadBytes)
                throw new InvalidDataException("Stored photo too large.");

            using var bitmap = SKBitmap.Decode(privatePath);
            if (bitmap is null || bitmap.Width < 1 || bitmap.Height < 1 ||
                (long)bitmap.Width * bitmap.Height > MaxPixels)
                throw new InvalidDataException("Invalid stored photo.");

            // Solid black pixel replacement: never use reversible CSS/blur overlays.
            using (var canvas = new SKCanvas(bitmap))
            using (var paint = new SKPaint { Color = SKColors.Black, IsAntialias = false,
                                           BlendMode = SKBlendMode.Src })
            {
                foreach (var r in regions)
                {
                    // Additional 16px margin around a redacted area prevents
                    // JPEG compression from revealing glyph outlines at edges.
                    const float pad = 16f;
                    var rectangle = new SKRect(
                        Math.Max(0, (float)(r.X * bitmap.Width) - pad),
                        Math.Max(0, (float)(r.Y * bitmap.Height) - pad),
                        Math.Min(bitmap.Width, (float)((r.X + r.Width) * bitmap.Width) + pad),
                        Math.Min(bitmap.Height, (float)((r.Y + r.Height) * bitmap.Height) + pad));
                    canvas.DrawRect(rectangle, paint);
                }
                canvas.Flush();
            }

            using var image = SKImage.FromBitmap(bitmap);
            using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 90);
            if (encoded is null) throw new InvalidDataException("Unable to encode image.");

            var bytes = encoded.ToArray();
            if (bytes.Length > PhotoStorage.MaxUploadBytes)
                throw new InvalidDataException("Prepared photo too large.");
            string draft = Draft(id);
            string temp = PathFor(id, "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                await File.WriteAllBytesAsync(temp, bytes, ct);
                File.Move(temp, draft, overwrite: true);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }

            return (bitmap.Width, bitmap.Height, regions.Count);
        }
        finally { gate.Release(); }
    }

    public async Task<(byte[] Bytes, long Version)?> ReadDraftSnapshotAsync(
        Guid id, CancellationToken ct)
    {
        var gate = Gate(id);
        await gate.WaitAsync(ct);
        try
        {
            if (!File.Exists(original.FullPath(id)) || !File.Exists(Draft(id)))
                return null;
            var bytes = await File.ReadAllBytesAsync(Draft(id), ct);
            return (bytes, Revisions.GetValueOrDefault(id));
        }
        finally { gate.Release(); }
    }

    public async Task<byte[]?> ReadDraftAsync(Guid id, CancellationToken ct) =>
        await ReadAsync(id, Draft(id), ct);

    public async Task<byte[]?> ReadSharedAsync(Guid id, CancellationToken ct) =>
        await ReadAsync(id, Shared(id), ct);

    private async Task<byte[]?> ReadAsync(Guid id, string path, CancellationToken ct)
    {
        var gate = Gate(id);
        await gate.WaitAsync(ct);
        try
        {
            // If the original was removed, an orphaned derivative is not served.
            return File.Exists(original.FullPath(id)) && File.Exists(path)
                ? await File.ReadAllBytesAsync(path, ct) : null;
        }
        finally { gate.Release(); }
    }

    public async Task<bool> PublishIfUnchangedAsync(
        Guid id, byte[] scannedDraft, long scannedVersion, CancellationToken ct)
    {
        var gate = Gate(id);
        await gate.WaitAsync(ct);
        try
        {
            string draft = Draft(id);
            if (Revisions.GetValueOrDefault(id) != scannedVersion ||
                !File.Exists(original.FullPath(id)) || !File.Exists(draft))
                return false;
            var current = await File.ReadAllBytesAsync(draft, ct);
            // A privacy scan result must apply to exactly the bytes made public.
            if (!CryptographicOperations.FixedTimeEquals(
                    SHA256.HashData(scannedDraft), SHA256.HashData(current)))
                return false;

            string temp = PathFor(id, "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                await File.WriteAllBytesAsync(temp, scannedDraft, ct);
                File.Move(temp, Shared(id), overwrite: true);
                return true;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        finally { gate.Release(); }
    }

    public async Task<bool> RevokeAsync(Guid id, CancellationToken ct)
    {
        var gate = Gate(id);
        await gate.WaitAsync(ct);
        try
        {
            Revisions.AddOrUpdate(id, 1L, static (_, old) => old + 1);
            string file = Shared(id);
            if (!File.Exists(file)) return false;
            File.Delete(file);
            return true;
        }
        finally { gate.Release(); }
    }

    // Serialize creation with deletion and share operations for this report.
    // This gate is process-local; it does not coordinate independent API replicas.
    public async Task<PhotoSaveStatus> SaveOriginalAsync(
        Guid id, IFormFile upload, CancellationToken ct)
    {
        var gate = Gate(id);
        await gate.WaitAsync(ct);
        try
        {
            var status = await original.SaveAsync(id, upload, ct);
            if (status == PhotoSaveStatus.Saved)
                Revisions.AddOrUpdate(id, 1L, static (_, old) => old + 1);
            return status;
        }
        finally { gate.Release(); }
    }

    public async Task<bool> DeleteAllAsync(Guid id, CancellationToken ct)
    {
        var gate = Gate(id);
        await gate.WaitAsync(ct);
        try
        {
            if (!original.Exists(id)) return false;
            Revisions.AddOrUpdate(id, 1L, static (_, old) => old + 1);
            if (File.Exists(Shared(id))) File.Delete(Shared(id));
            if (File.Exists(Draft(id))) File.Delete(Draft(id));
            return original.Delete(id);
        }
        finally { gate.Release(); }
    }
}
