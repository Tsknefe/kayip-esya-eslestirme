using KayipEsya.Api.Services;
using SkiaSharp;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PhotoEvidenceReviewTests
{
    [Fact]
    public void NoComparablePhotoIsExplicitlyUnavailable()
    {
        Assert.Equal(PhotoEvidenceReview.PhotoUnavailable,
            PhotoEvidenceReview.Classify(0.948, null));
        var score = HybridMatchingService.Combine(0.948, null);
        Assert.Equal(0.948, score.Score);
    }

    [Fact]
    public void SameImageIsNotMistakenForVerifiedOwnership()
    {
        Assert.Equal(PhotoEvidenceReview.VisualUnverified,
            PhotoEvidenceReview.Classify(0.948, 1));
    }

    [Theory]
    [InlineData(0.95, 0.75)]
    [InlineData(0.948, 0.60)]
    [InlineData(0.80, 0.25)]
    public void MeaningfulGapBetweenTextAndImageRequestsManualReview(
        double text, double photo)
    {
        Assert.Equal(PhotoEvidenceReview.VisualBelowText,
            PhotoEvidenceReview.Classify(text, photo));
        // A high blended score cannot silently suppress the discrepancy.
        var combined = HybridMatchingService.Combine(text, photo);
        Assert.True(combined.PhotoUsed);
        Assert.Equal(PhotoEvidenceReview.VisualBelowText,
            PhotoEvidenceReview.Classify(combined.TextScore, combined.ImageScore));
    }

    [Theory]
    [InlineData(0.95, 0.76)]
    [InlineData(0.50, 0.50)]
    [InlineData(0.40, 0.85)]
    public void ModestOrInverseGapDoesNotClaimImagesAreTheSameItem(
        double text, double photo)
    {
        Assert.Equal(PhotoEvidenceReview.VisualUnverified,
            PhotoEvidenceReview.Classify(text, photo));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    public void RejectsInvalidScoreValues(double value)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PhotoEvidenceReview.Classify(value, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PhotoEvidenceReview.Classify(0.5, value));
    }

    [Fact]
    public void TwoOpposingSyntheticPatternsStillProduceHighHybridScoreAndWarning()
    {
        string vertical = WritePattern(vertical: true);
        string horizontal = WritePattern(vertical: false);
        try
        {
            var a = PhotoSimilarity.TryFingerprint(vertical);
            var b = PhotoSimilarity.TryFingerprint(horizontal);
            Assert.NotNull(a);
            Assert.NotNull(b);
            Assert.True(PhotoSimilarity.HasUsableTexture(a));
            Assert.True(PhotoSimilarity.HasUsableTexture(b));

            double selfScore = PhotoSimilarity.Score(a, a);
            double otherScore = PhotoSimilarity.Score(a, b);

            Assert.Equal(1, selfScore);
            Assert.InRange(otherScore, 0, 0.75);
            Assert.Equal(PhotoEvidenceReview.VisualBelowText,
                PhotoEvidenceReview.Classify(0.948, otherScore));
            var blend = HybridMatchingService.Combine(0.948, otherScore);
            Assert.True(blend.Score >= 0.70); // Why blended rank is not identity proof.
            Assert.True(blend.Score < 0.948);
        }
        finally
        {
            File.Delete(vertical);
            File.Delete(horizontal);
        }
    }

    private static string WritePattern(bool vertical)
    {
        string path = Path.Combine(Path.GetTempPath(),
            "kayip-negative-" + Guid.NewGuid().ToString("N") + ".png");
        using var bmp = new SKBitmap(180, 160);
        for (int y = 0; y < bmp.Height; y++)
        for (int x = 0; x < bmp.Width; x++)
        {
            int stripe = vertical ? x / 20 : y / 20;
            bmp.SetPixel(x, y, stripe % 2 == 0 ? SKColors.White : SKColors.Black);
        }
        using var image = SKImage.FromBitmap(bmp);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, encoded.ToArray());
        return path;
    }
}
