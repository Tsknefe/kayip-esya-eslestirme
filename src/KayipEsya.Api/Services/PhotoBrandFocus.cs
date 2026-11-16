using SkiaSharp;

namespace KayipEsya.Api.Services;

/// <summary>
/// A bounded, owner-only focus crop of an already sanitized, privately stored
/// photograph. It does not persist a second photo or OCR text.
/// </summary>
public static class PhotoBrandFocus
{
    public sealed record Region(double X, double Y, double Width, double Height);

    public static bool IsValid(Region? region) =>
        region is not null &&
        double.IsFinite(region.X) && double.IsFinite(region.Y) &&
        double.IsFinite(region.Width) && double.IsFinite(region.Height) &&
        region.X >= 0 && region.Y >= 0 &&
        region.Width >= 0.015 && region.Height >= 0.015 &&
        region.X < 1 && region.Y < 1 &&
        region.X + region.Width <= 1.00000001 &&
        region.Y + region.Height <= 1.00000001;

    public static byte[] CreateFocusedJpeg(string sourcePath, Region region)
    {
        if (!IsValid(region)) throw new ArgumentException("Invalid brand region.", nameof(region));
        if (!File.Exists(sourcePath)) throw new FileNotFoundException("Private photo missing.");
        if (new FileInfo(sourcePath).Length > PhotoStorage.MaxUploadBytes)
            throw new InvalidDataException("Photo too large.");

        using var original = SKBitmap.Decode(sourcePath);
        if (original is null || original.Width < 1 || original.Height < 1 ||
            (long)original.Width * original.Height > 12_000_000)
            throw new InvalidDataException("Invalid photo.");

        int x0 = Math.Clamp((int)Math.Floor(region.X * original.Width), 0, original.Width - 1);
        int y0 = Math.Clamp((int)Math.Floor(region.Y * original.Height), 0, original.Height - 1);
        int x1 = Math.Clamp((int)Math.Ceiling((region.X + region.Width) * original.Width), x0 + 1, original.Width);
        int y1 = Math.Clamp((int)Math.Ceiling((region.Y + region.Height) * original.Height), y0 + 1, original.Height);
        int cw = x1 - x0, ch = y1 - y0;

        // Upscale a small label modestly for readability, do not invent pixels
        // or claim magnification makes an illegible logo legible.
        double scale = Math.Min(3.0, 1024.0 / Math.Max(cw, ch));
        int outW = Math.Max(1, (int)Math.Round(cw * scale));
        int outH = Math.Max(1, (int)Math.Round(ch * scale));
        using var target = new SKBitmap(outW, outH, false);
        using (var canvas = new SKCanvas(target))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(original,
                new SKRect(x0, y0, x1, y1),
                new SKRect(0, 0, outW, outH),
                new SKSamplingOptions(SKFilterMode.Linear));
            canvas.Flush();
        }
        using var image = SKImage.FromBitmap(target);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        if (jpeg is null) throw new InvalidDataException("Unable to encode cropped photo.");
        return jpeg.ToArray();
    }
}
