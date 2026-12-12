using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PhotoReportConsistencyTests
{
    private static ItemReport SamsungReport() => new()
    {
        Title = "Siyah Samsung Kulaklik",
        Category = "Elektronik",
        Color = "Siyah",
        Brand = "Samsung",
        LocationText = "Kutuphane"
    };

    private static LocalAiService.VisionSuggestion Vision(
        string? type, string? color, string? brand) =>
        new(type, color, brand, true, "ollama_vision_model_v1", "Model onerisi");

    private static PhotoReportConsistency.FieldCheck Field(
        PhotoReportConsistency.Result result, string name) =>
        Assert.Single(result.Fields, x => x.Field == name);

    [Fact]
    public void RealJblExample_UnknownBrandRequiresHumanReviewWithoutFalseConflict()
    {
        var report = SamsungReport();
        var result = PhotoReportConsistency.Compare(
            report, Vision("Kulaklık", "Siyah", null));

        Assert.True(result.RequiresUserReview);
        Assert.False(result.HasPotentialConflict);
        Assert.Equal("match", Field(result, "category").Status);
        Assert.Equal("match", Field(result, "color").Status);
        Assert.Equal("unverified", Field(result, "brand").Status);
        Assert.Null(Field(result, "brand").SuggestedValue);
        Assert.Equal("Samsung", report.Brand); // No mutation
    }

    [Fact]
    public void RecognizedJblVersusReportSamsungIsFlaggedAsPossibleConflict()
    {
        var result = PhotoReportConsistency.Compare(
            SamsungReport(), Vision("Kulaklık", "Siyah", "JBL"));

        Assert.True(result.RequiresUserReview);
        Assert.True(result.HasPotentialConflict);
        Assert.Equal("possible_conflict", Field(result, "brand").Status);
        Assert.Equal("JBL", Field(result, "brand").SuggestedValue);
    }

    [Fact]
    public void RecognizedSamsungMatchingReportIsOnlyAnAdvisoryMatch()
    {
        var result = PhotoReportConsistency.Compare(
            SamsungReport(), Vision("Kulaklık", "Siyah", "Samsung"));
        Assert.False(result.HasPotentialConflict);
        Assert.All(result.Fields, x => Assert.Equal("match", x.Status));
        Assert.True(result.RequiresUserReview);
    }

    [Fact]
    public void DifferentColorProducesPotentialConflict()
    {
        var result = PhotoReportConsistency.Compare(
            SamsungReport(), Vision("Kulaklık", "Beyaz", null));
        Assert.True(result.HasPotentialConflict);
        Assert.Equal("possible_conflict", Field(result, "color").Status);
        Assert.Equal("unverified", Field(result, "brand").Status);
    }

    [Fact]
    public void DifferentTypeProducesPotentialConflict()
    {
        var result = PhotoReportConsistency.Compare(
            SamsungReport(), Vision("Çanta", "Siyah", null));
        Assert.True(result.HasPotentialConflict);
        Assert.Equal("possible_conflict", Field(result, "category").Status);
    }

    [Fact]
    public void LegacySpecificCategoryAndTurkishCasingRemainComparable()
    {
        var report = SamsungReport();
        report.Category = "KULAKLIK";
        report.Color = "siyah";
        var result = PhotoReportConsistency.Compare(
            report, Vision("Kulaklık", "SİYAH", null));
        Assert.Equal("match", Field(result, "category").Status);
        Assert.Equal("match", Field(result, "color").Status);
    }

    [Fact]
    public void UnknownObjectTypeNeverProducesFalseCategoryConflict()
    {
        var result = PhotoReportConsistency.Compare(
            SamsungReport(), Vision("Diğer", "Siyah", null));
        Assert.Equal("unverified", Field(result, "category").Status);
        Assert.False(result.HasPotentialConflict);
    }

    [Fact]
    public void EmptyReportBrandRequiresReviewButNotFalseConflict()
    {
        var report = SamsungReport();
        report.Brand = null;
        var result = PhotoReportConsistency.Compare(
            report, Vision("Kulaklık", "Siyah", "JBL"));
        Assert.Equal("missing_in_report", Field(result, "brand").Status);
        Assert.False(result.HasPotentialConflict);
    }

    [Fact]
    public void NoModelAttributesCannotBePresentedAsVerified()
    {
        var result = PhotoReportConsistency.Compare(
            SamsungReport(), Vision(null, null, null));
        Assert.All(result.Fields, x => Assert.Equal("unverified", x.Status));
        Assert.True(result.RequiresUserReview);
        Assert.False(result.HasPotentialConflict);
    }

    [Theory]
    [InlineData("Termos", "Termos", "match")]
    [InlineData("Termos", "Matara", "possible_conflict")]
    [InlineData("Matara", "Termos", "possible_conflict")]
    [InlineData("Elektronik", "Hesap Makinesi", "match")]
    [InlineData("Hesap Makinesi", "calculator", "match")]
    [InlineData("Kişisel Eşya", "Termos", "match")]
    [InlineData("Belirtilmemiş", "Termos", "missing_in_report")]
    [InlineData("Termos", "unknown arbitrary text", "unverified")]
    public void ExpandedTypesRemainAdvisory(string category, string prediction, string status)
    {
        var report = SamsungReport();
        report.Category = category;
        var result = PhotoReportConsistency.Compare(report, Vision(prediction, null, null));
        Assert.Equal(status, Field(result, "category").Status);
        Assert.True(result.RequiresUserReview);
        Assert.Equal(category, report.Category);
    }

    [Fact]
    public void PersonalCategoriesAcceptSingularAndPluralParentLabels()
    {
        var report = SamsungReport();
        report.Category = "Kişisel Eşyalar";
        var result = PhotoReportConsistency.Compare(
            report, Vision("Cüzdan", "Siyah", null));
        Assert.Equal("match", Field(result, "category").Status);
    }
}
