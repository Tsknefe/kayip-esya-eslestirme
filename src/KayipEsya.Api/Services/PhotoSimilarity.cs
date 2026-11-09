using System.Numerics;
using SkiaSharp;

namespace KayipEsya.Api.Services;

public sealed record PhotoFingerprint(ulong DifferenceHash, double MeanRed,
    double MeanGreen, double MeanBlue, int LuminanceRange);

/// <summary>
/// Lightweight perceptual comparison, not an object detector or ownership proof.
/// A 9x8 grayscale difference hash is combined with mean RGB distance.
/// Computes only from already-sanitized images stored by PhotoStorage.
/// </summary>
public static class PhotoSimilarity
{
    public static PhotoFingerprint? TryFingerprint(string sanitizedFile)
    {
        if (!File.Exists(sanitizedFile)) return null;
        using var bitmap = SKBitmap.Decode(sanitizedFile);
        if (bitmap is null || bitmap.Width < 1 || bitmap.Height < 1) return null;

        var gray = new int[8, 9];
        double sumR = 0, sumG = 0, sumB = 0;
        int minL = 255, maxL = 0;
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 9; x++)
        {
            int sx = Math.Clamp((int)((x + 0.5) * bitmap.Width / 9), 0, bitmap.Width - 1);
            int sy = Math.Clamp((int)((y + 0.5) * bitmap.Height / 8), 0, bitmap.Height - 1);
            SKColor c = bitmap.GetPixel(sx, sy);
            int lum = (2126 * c.Red + 7152 * c.Green + 722 * c.Blue) / 10000;
            gray[y, x] = lum;
            minL = Math.Min(minL, lum);
            maxL = Math.Max(maxL, lum);
            sumR += c.Red;
            sumG += c.Green;
            sumB += c.Blue;
        }

        ulong hash = 0;
        int bit = 0;
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++, bit++)
        {
            if (gray[y, x] > gray[y, x + 1])
                hash |= 1UL << bit;
        }

        return new PhotoFingerprint(hash, sumR / 72, sumG / 72, sumB / 72,
            maxL - minL);
    }

    public static double Score(PhotoFingerprint source, PhotoFingerprint candidate)
    {
        int differences = BitOperations.PopCount(
            source.DifferenceHash ^ candidate.DifferenceHash);
        double shape = 1.0 - differences / 64.0;
        double color = 1.0 - (
            Math.Abs(source.MeanRed - candidate.MeanRed) +
            Math.Abs(source.MeanGreen - candidate.MeanGreen) +
            Math.Abs(source.MeanBlue - candidate.MeanBlue)) / (3.0 * 255.0);
        return Math.Round(Math.Clamp(0.8 * shape + 0.2 * color, 0, 1), 4);
    }

    public static bool HasUsableTexture(PhotoFingerprint fingerprint) =>
        fingerprint.LuminanceRange >= 12;
}
