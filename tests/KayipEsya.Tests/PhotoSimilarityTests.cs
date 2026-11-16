using KayipEsya.Api.Services;
using SkiaSharp;
using Xunit;

namespace KayipEsya.Tests;

public class PhotoSimilarityTests
{
    [Fact]
    public void SameTexturedImageHasPerfectSimilarity()
    {
        string path = MakeImage(invert: false);
        try
        {
            var fingerprint = PhotoSimilarity.TryFingerprint(path);
            Assert.NotNull(fingerprint);
            Assert.True(PhotoSimilarity.HasUsableTexture(fingerprint));
            Assert.Equal(1.0, PhotoSimilarity.Score(fingerprint, fingerprint));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void DifferentTexturedImagesGetDifferentFingerprints()
    {
        string first = MakeImage(invert: false);
        string second = MakeImage(invert: true);
        try
        {
            var a = PhotoSimilarity.TryFingerprint(first);
            var b = PhotoSimilarity.TryFingerprint(second);
            Assert.NotNull(a);
            Assert.NotNull(b);
            Assert.True(PhotoSimilarity.HasUsableTexture(a));
            Assert.True(PhotoSimilarity.HasUsableTexture(b));
            Assert.True(PhotoSimilarity.Score(a, b) < 1.0);
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }

    [Fact]
    public void FlatImageCannotYieldReliableSimilarity()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png");
        try
        {
            using var bitmap = new SKBitmap(64, 64);
            bitmap.Erase(SKColors.Blue);
            using var image = SKImage.FromBitmap(bitmap);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, encoded.ToArray());
            var fingerprint = PhotoSimilarity.TryFingerprint(path);
            Assert.NotNull(fingerprint);
            Assert.False(PhotoSimilarity.HasUsableTexture(fingerprint));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    private static string MakeImage(bool invert)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".png");
        using var bitmap = new SKBitmap(90, 80);
        for (int y = 0; y < bitmap.Height; y++)
        for (int x = 0; x < bitmap.Width; x++)
        {
            int value = (x * 4 + y * 2) % 256;
            if (invert) value = 255 - value;
            bitmap.SetPixel(x, y, new SKColor(
                (byte)value, (byte)((value + 17) % 256),
                (byte)((value + 43) % 256)));
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, encoded.ToArray());
        return path;
    }
}
