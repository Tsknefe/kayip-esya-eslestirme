using SkiaSharp;

namespace KayipEsya.Api.Services;

public enum PhotoSaveStatus { Saved, InvalidImage, TooLarge, AlreadyExists }

/// <summary>
/// Prototype single-photo-per-report storage in an OS-private directory.
/// Never trusts client filenames, paths, declared MIME types or extensions.
/// Re-encoding to JPEG strips EXIF/GPS and other source metadata.
/// </summary>
public sealed class PhotoStorage(IConfiguration configuration)
{
    public const long MaxUploadBytes = 5L * 1024 * 1024;
    public const long MaxRequestBytes = 6L * 1024 * 1024;
    private const long MaxPixels = 12_000_000;
    private const int MaxSide = 1280;
    private const int ThumbSide = 320;

    private string Root
    {
        get
        {
            var path = configuration["PhotoStorage:Root"];
            if (string.IsNullOrWhiteSpace(path))
            {
                string data = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(data))
                    throw new InvalidOperationException("Private local storage is not available.");
                path = Path.Combine(data, "KayipEsya", "photos");
            }
            return Path.GetFullPath(path);
        }
    }

    public string FullPath(Guid reportId, bool thumbnail = false) =>
        Path.Combine(Root, $"{reportId:N}{(thumbnail ? ".thumb" : "")}.jpg");

    public bool Exists(Guid reportId) => File.Exists(FullPath(reportId));

    private static SKData? Reencode(SKBitmap original, int maxSide, int quality)
    {
        double scale = Math.Min(1.0, (double)maxSide / Math.Max(original.Width, original.Height));
        int width = Math.Max(1, (int)Math.Round(original.Width * scale));
        int height = Math.Max(1, (int)Math.Round(original.Height * scale));

        using var bitmap = new SKBitmap(width, height, false);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(original, new SKRect(0, 0, width, height),
                new SKSamplingOptions(SKFilterMode.Linear));
            canvas.Flush();
        }
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Jpeg, quality);
    }

    public async Task<PhotoSaveStatus> SaveAsync(Guid reportId, IFormFile upload, CancellationToken ct)
    {
        if (upload.Length <= 0) return PhotoSaveStatus.InvalidImage;
        if (upload.Length > MaxUploadBytes) return PhotoSaveStatus.TooLarge;
        string originalPath = FullPath(reportId);
        string thumbPath = FullPath(reportId, thumbnail: true);

        if (File.Exists(originalPath)) return PhotoSaveStatus.AlreadyExists;

        using var input = new MemoryStream((int)upload.Length);
        await upload.CopyToAsync(input, ct);
        if (input.Length > MaxUploadBytes) return PhotoSaveStatus.TooLarge;
        var bytes = input.ToArray();

        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null ||
            codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg
                or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp) ||
            codec.Info.Width < 1 || codec.Info.Height < 1 ||
            (long)codec.Info.Width * codec.Info.Height > MaxPixels)
            return PhotoSaveStatus.InvalidImage;

        using var bitmap = SKBitmap.Decode(data);
        if (bitmap is null) return PhotoSaveStatus.InvalidImage;

        using var encoded = Reencode(bitmap, MaxSide, 85);
        using var thumb = Reencode(bitmap, ThumbSide, 75);
        if (encoded is null || thumb is null) return PhotoSaveStatus.InvalidImage;

        Directory.CreateDirectory(Root);
        bool originalCreated = false;
        try
        {
            await using (var stream = new FileStream(
                originalPath, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 81920, useAsync: true))
            {
                originalCreated = true;
                await stream.WriteAsync(encoded.ToArray(), ct);
            }
            await using (var stream = new FileStream(
                thumbPath, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 81920, useAsync: true))
            {
                await stream.WriteAsync(thumb.ToArray(), ct);
            }
            return PhotoSaveStatus.Saved;
        }
        catch (IOException) when (File.Exists(originalPath) && !originalCreated)
        {
            return PhotoSaveStatus.AlreadyExists;
        }
        catch
        {
            if (originalCreated)
            {
                try { File.Delete(originalPath); } catch (IOException) { }
                try { File.Delete(thumbPath); } catch (IOException) { }
            }
            throw;
        }
    }

    public bool Delete(Guid reportId)
    {
        string path = FullPath(reportId);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        string thumb = FullPath(reportId, thumbnail: true);
        if (File.Exists(thumb)) File.Delete(thumb);
        return true;
    }
}
