using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public sealed class HybridMatchingServiceTests
{
    [Fact]
    public void TextOnlyFallsBackWithoutPhotoPenalty()
    {
        var result = HybridMatchingService.Combine(0.82, null);
        Assert.Equal(0.82, result.Score);
        Assert.Equal(0.82, result.TextScore);
        Assert.Null(result.ImageScore);
        Assert.False(result.PhotoUsed);
    }

    [Fact]
    public void IdenticalTextAndImageYieldPerfectScore()
    {
        var result = HybridMatchingService.Combine(1, 1);
        Assert.Equal(1, result.Score);
        Assert.True(result.PhotoUsed);
        Assert.Equal(1, result.ImageScore);
    }

    [Fact]
    public void ImageAdjustsTextScoreWithoutReplacingIt()
    {
        var result = HybridMatchingService.Combine(0.8, 0.4);
        Assert.Equal(0.7, result.Score);
        Assert.Equal(0.8, result.TextScore);
        Assert.Equal(0.4, result.ImageScore);
    }

    [Fact]
    public void UnrelatedImageCannotMakeWeakTextMatchPerfect()
    {
        var result = HybridMatchingService.Combine(0.45, 1);
        Assert.Equal(0.5875, result.Score);
    }

    [Fact]
    public void RejectsNonFiniteAndOutOfRangeScores()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HybridMatchingService.Combine(double.NaN, null));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HybridMatchingService.Combine(0.8, double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HybridMatchingService.Combine(-0.1, null));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HybridMatchingService.Combine(0.5, 1.1));
    }
}
