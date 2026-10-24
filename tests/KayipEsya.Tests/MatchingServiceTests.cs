using Xunit;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;

namespace KayipEsya.Tests;

public class MatchingServiceTests
{
    private static ItemReport Report(ReportType type) => new()
    {
        ReportType = type,
        Category = "Kulaklık",
        Color = "Siyah",
        Brand = "Sony",
        LocationText = "Teknoloji Fakültesi A Blok",
        Title = "Kablosuz kulaklık",
        OccurredAtUtc = new DateTime(2026, 10, 24, 9, 0, 0, DateTimeKind.Utc)
    };

    [Fact]
    public void OppositeType_IdenticalFields_IsPerfectScore()
    {
        Assert.Equal(1.0, MatchingService.Similarity(Report(ReportType.Lost), Report(ReportType.Found)));
    }

    [Fact]
    public void SameType_NeverMatches()
    {
        Assert.Equal(0, MatchingService.Similarity(Report(ReportType.Lost), Report(ReportType.Lost)));
    }

    [Fact]
    public void DifferentCategory_NeverMatches()
    {
        var found = Report(ReportType.Found);
        found.Category = "Telefon";
        Assert.Equal(0, MatchingService.Similarity(Report(ReportType.Lost), found));
    }

    [Fact]
    public void TurkishLetterNormalization_IsConsistent()
    {
        Assert.Equal("siyah kulaklik", MatchingService.Normalize("SİYAH KULAKLIK"));
    }

    [Fact]
    public void MissingColor_DoesNotGetColorPoints()
    {
        var found = Report(ReportType.Found);
        found.Color = null;
        Assert.True(MatchingService.Similarity(Report(ReportType.Lost), found) < 1.0);
    }

    [Fact]
    public void TimeDecay_ReducesScore()
    {
        var found = Report(ReportType.Found);
        found.OccurredAtUtc = found.OccurredAtUtc.AddDays(7);
        Assert.True(MatchingService.Similarity(Report(ReportType.Lost), found) < 1.0);
    }
}
