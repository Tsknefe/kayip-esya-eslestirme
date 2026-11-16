using SkiaSharp;

namespace KayipEsya.Api.Services;

public sealed record PhotoColorSuggestion(
    string SuggestedColor,
    double SampleShare,
    string Method,
    string Note);

/// <summary>
/// Heuristic color estimate over the central portion of a previously validated,
/// re-encoded JPEG. It does not detect objects or prove item ownership.
/// </summary>
public static class PhotoColorAnalyzer
{
    public static PhotoColorSuggestion Analyze(string sanitizedPhotoPath)
    {
        using var bitmap = SKBitmap.Decode(sanitizedPhotoPath);
        if (bitmap is null || bitmap.Width < 1 || bitmap.Height < 1)
            throw new InvalidDataException("Saved photo cannot be decoded.");

        var tally = new Dictionary<string, int>(StringComparer.Ordinal);
        const int divisions = 16;
        for (int y = 0; y < divisions; y++)
        {
            for (int x = 0; x < divisions; x++)
            {
                // Skip the outermost 10% to reduce the influence of backgrounds.
                int px = Math.Clamp(
                    (int)(bitmap.Width * (0.10 + 0.80 * (x + 0.5) / divisions)),
                    0, bitmap.Width - 1);
                int py = Math.Clamp(
                    (int)(bitmap.Height * (0.10 + 0.80 * (y + 0.5) / divisions)),
                    0, bitmap.Height - 1);
                string label = Classify(bitmap.GetPixel(px, py));
                tally[label] = tally.GetValueOrDefault(label) + 1;
            }
        }

        var dominant = tally.OrderByDescending(p => p.Value)
            .ThenBy(p => p.Key, StringComparer.Ordinal).First();
        return new PhotoColorSuggestion(
            dominant.Key,
            Math.Round((double)dominant.Value / (divisions * divisions), 2),
            "central_pixel_palette_v1",
            "Bu renk fotografin merkez bolgesindeki piksellerden tahmin edildi. " +
            "Esya rengiyle ayni olmayabilir; kaydetmeden once kontrol edin.");
    }

    private static string Classify(SKColor color)
    {
        double r = color.Red / 255.0;
        double g = color.Green / 255.0;
        double b = color.Blue / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;
        double saturation = max <= 0 ? 0 : delta / max;

        if (max < 0.24) return "Siyah";
        if (saturation < 0.16)
        {
            if (min > 0.82) return "Beyaz";
            return "Gri";
        }
        double hue;
        if (max == r) hue = 60.0 * ((g - b) / delta);
        else if (max == g) hue = 60.0 * ((b - r) / delta + 2);
        else hue = 60.0 * ((r - g) / delta + 4);
        if (hue < 0) hue += 360.0;

        if (hue < 15 || hue >= 345) return "Kırmızı";
        if (hue < 42) return max < 0.65 ? "Kahverengi" : "Turuncu";
        if (hue < 68) return "Sarı";
        if (hue < 165) return "Yeşil";
        if (hue < 195) return "Turkuaz";
        if (hue < 260) return "Mavi";
        if (hue < 300) return "Mor";
        return "Pembe";
    }
}
