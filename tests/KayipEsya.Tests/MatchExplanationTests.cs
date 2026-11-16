using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public sealed class MatchExplanationTests
{
    [Fact]
    public void InactiveReportHasOwnExplanation()
    {
        var result = MatchExplanation.Build(false, 0, 0, 0, false, false, .45);
        Assert.Equal("source_inactive", result.Code);
        Assert.False(result.PartialScan);
    }

    [Fact]
    public void NoOppositeReportsIsNotConfusedWithWeakScores()
    {
        var result = MatchExplanation.Build(true, 0, 0, 0, false, false, .45);
        Assert.Equal("no_opposite_reports", result.Code);
        Assert.False(result.PhotoComparisonUsed);
    }

    [Fact]
    public void CategoryDifferenceIsExplainedWithoutExposingAnyCandidates()
    {
        var result = MatchExplanation.Build(true, 3, 0, 0, false, false, .45);
        Assert.Equal("no_category_candidates", result.Code);
        Assert.DoesNotContain("Samsung", result.Message);
    }

    [Fact]
    public void WeakSimilarCategoryCandidatesAreExplained()
    {
        var result = MatchExplanation.Build(true, 3, 2, 0, false, false, .8);
        Assert.Equal("below_threshold", result.Code);
        Assert.Equal(.8, result.Threshold);
    }

    [Fact]
    public void PartialSampleIsNotMistakenForExhaustiveSearch()
    {
        var result = MatchExplanation.Build(true, 200, 0, 0, true, false, .45);
        Assert.True(result.PartialScan);
        Assert.Contains("200", result.Message);
        Assert.Equal("no_category_candidates", result.Code);
    }

    [Fact]
    public void ResultsAvailableDoesNotRevealBelowThresholdCandidateInfo()
    {
        var result = MatchExplanation.Build(true, 5, 2, 1, false, true, .45);
        Assert.Equal("matches_available", result.Code);
        Assert.True(result.PhotoComparisonUsed);
        Assert.DoesNotContain("5", result.Message);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(.44)]
    [InlineData(1.01)]
    public void InvalidThresholdRejected(double score)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => MatchExplanation.Build(true, 1, 1, 0, false, false, score));
    }

    [Fact]
    public void ImpossibleCountsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => MatchExplanation.Build(true, 1, 2, 0, false, false, .45));
    }
}
