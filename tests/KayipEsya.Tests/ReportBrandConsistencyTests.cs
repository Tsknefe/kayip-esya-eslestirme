using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public sealed class ReportBrandConsistencyTests
{
    [Theory]
    [InlineData("Siyah Samsung Kulaklık", "Samsung")]
    [InlineData("Siyah JBL Kulaklık", "JBL")]
    [InlineData("Sony kulaklık", "Sony")]
    [InlineData("JBL Tune kablosuz kulaklık", "JBL Tune 230NC")]
    [InlineData("SAMSUNG kulaklık", "Samsung")]
    public void MatchingTitleAndBrandAreTextuallyConsistent(string title, string brand)
    {
        var result = ReportBrandConsistency.Inspect(title, brand);
        Assert.Equal("match", result.Status);
        Assert.False(result.RequiresCorrection);
    }

    [Theory]
    [InlineData("Siyah Samsung Kulaklık", "JBL")]
    [InlineData("JBL kulaklık", "Samsung")]
    [InlineData("Sony kulaklık", "Huawei")]
    public void ConflictingFieldsRequireCorrectionOfBothValues(string title, string brand)
    {
        var result = ReportBrandConsistency.Inspect(title, brand);
        Assert.Equal("possible_conflict", result.Status);
        Assert.True(result.RequiresCorrection);
    }

    [Fact]
    public void MissingBrandCannotSilentlyValidateTitleMentioningSamsung()
    {
        var result = ReportBrandConsistency.Inspect("Samsung kulaklık", null);
        Assert.Equal("brand_missing", result.Status);
        Assert.True(result.RequiresCorrection);
    }

    [Fact]
    public void MultipleBrandsInTitleAreAmbiguous()
    {
        var result = ReportBrandConsistency.Inspect("Samsung JBL siyah kulaklık", "JBL");
        Assert.Equal("ambiguous_title", result.Status);
        Assert.True(result.RequiresCorrection);
    }

    [Theory]
    [InlineData("Siyah kulaklık", "JBL")]
    [InlineData("Siyah kulaklık", null)]
    [InlineData("Yeni kulaklik", "XYZ-LocalBrand")]
    public void NoKnownBrandInTitleIsNeverCalledVerified(string title, string? brand)
    {
        var result = ReportBrandConsistency.Inspect(title, brand);
        Assert.Equal("not_verifiable", result.Status);
        Assert.False(result.RequiresCorrection);
    }

    [Fact]
    public void OnlyWholeWordsMatchBrandNames()
    {
        var result = ReportBrandConsistency.Inspect("Sonya kulaklık", "JBL");
        Assert.Equal("not_verifiable", result.Status);
        Assert.False(result.RequiresCorrection);
    }
}
