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

    [Fact]
    public void NoPhotoMouseScenarioScoresTheSameInTextAndHybrid()
    {
        var lost = Report(ReportType.Lost);
        var found = Report(ReportType.Found);
        lost.Category = found.Category = "Elektronik";
        lost.Brand = found.Brand = "Logitech";
        lost.Title = "Siyah kablosuz Mouse";
        found.Title = "Logitech bilgisayar faresi";
        lost.LocationText = "Kampüs Merkez Kütüphanesi";
        found.LocationText = "Kampüs Merkez Kütüphanesi Girişi";
        var score = MatchingService.Similarity(lost, found);
        Assert.Equal(0.885, score);
        Assert.Equal(new HybridScore(score, score, null, false), HybridMatchingService.Combine(score, null));

        // The same brand, colour, date and place do not compensate for a different object.
        found.Title = "Logitech kablosuz klavye";
        Assert.Null(MatchingService.TrySimilarity(lost, found));
        lost.Title = "Logitech G305 mouse";
        found.Title = "Logitech M185 bilgisayar faresi";
        Assert.Null(MatchingService.TrySimilarity(lost, found));
        found.Title = "Logitech G305 bilgisayar faresi";
        Assert.InRange(MatchingService.Similarity(lost, found), 0.45, 1);
    }

    [Fact]
    public void SimilarIndependentDescriptionSupportsDifferentTitlesWithinFixedBudget()
    {
        var lost = Report(ReportType.Lost);
        var found = Report(ReportType.Found);
        lost.Title = "Kulaklığımı arıyorum";
        found.Title = "Wireless headphones found";
        found.Brand = lost.Brand = null;
        found.Color = lost.Color = null;
        double withoutDescription = MatchingService.Similarity(lost, found);
        lost.Description = "Sol menteşede yıldız çıkartması, çift düğme";
        found.Description = "Sol menteşede yıldız çıkartması, çift düğme";
        double supported = MatchingService.Similarity(lost, found);
        Assert.True(supported > withoutDescription);
        Assert.InRange(supported - withoutDescription, 0.001, 0.05);
        found.Description = "Kumaş yüzey çizikli";
        Assert.True(MatchingService.Similarity(lost, found) < supported);
    }

    [Fact]
    public void UnknownItemNeedsDistinctiveTitleAndCorroborationAcrossCategories()
    {
        var lost = Report(ReportType.Lost);
        var found = Report(ReportType.Found);
        lost.Category = "Diğer";
        found.Category = "Sınıflandırılmamış";
        lost.Title = "Ahşap kalimba";
        found.Title = "Ceviz kalimba";
        Assert.Null(MatchingService.TrySimilarity(lost, found));
        lost.Description = "Oyma yaprak motifi alt kenarda";
        found.Description = "Oyma yaprak motifi alt kenarda";
        Assert.InRange(MatchingService.Similarity(lost, found), 0.45, 0.92);
        found.Title = "Ahşap el işi";
        Assert.Null(MatchingService.TrySimilarity(lost, found));
    }

    [Fact]
    public void UnknownTitlesAloneCanEstablishDistinctiveSharedTypeWithoutBrandOrColour()
    {
        var lost = Report(ReportType.Lost);
        var found = Report(ReportType.Found);
        lost.Category = "";
        found.Category = "Diğer";
        lost.Title = "Verniyerli kumpas";
        found.Title = "Verniyerli kumpas bulundu";
        lost.Brand = found.Brand = lost.Color = found.Color = null;
        Assert.InRange(MatchingService.Similarity(lost, found), 0.45, 0.7);
    }

    [Fact]
    public void RepeatedMetadataOrSensitiveLegacyTextIsNotIndependentItemEvidence()
    {
        var lost = Report(ReportType.Lost);
        var found = Report(ReportType.Found);
        lost.Category = found.Category = "Diğer";
        lost.Title = "Sony siyah cihaz";
        found.Title = "Sony siyah elektronik";
        lost.Description = found.Description = "Sony marka siyah cihaz";
        Assert.Null(MatchingService.TrySimilarity(lost, found));

        lost.Title = "Kalimba";
        found.Title = "Kalimba";
        lost.Description = found.Description = "sentetik.ornek@example.test";
        Assert.Null(MatchingService.TrySimilarity(lost, found));
    }

    [Fact]
    public void MissingFieldsDoNotBecomeMatchesByEquality()
    {
        var lost = new ItemReport { ReportType = ReportType.Lost, Title = "Fare" };
        var found = new ItemReport { ReportType = ReportType.Found, Title = "Mouse" };
        Assert.Equal(.45, MatchingService.Similarity(lost, found));
        lost.Color = found.Color = "Belirtilmemiş";
        lost.Brand = found.Brand = "N/A";
        lost.LocationText = found.LocationText = "Bilinmiyor";
        Assert.Equal(.45, MatchingService.Similarity(lost, found));
        found.Title = "Keyboard";
        Assert.Equal(0, MatchingService.Similarity(lost, found));
    }
    [Theory]
    [InlineData("Telefonumun kılıfını kaybettim", "Black phone case", "Telefon", "Belirtilmemiş", "Telefon")]
    [InlineData("Fare altlığımı kaybettim", "Mause pad", "Elektronik", "Belirtilmemiş", "Kablosuz mouse")]
    [InlineData("Dizüstü bilgisayar çantamı kaybettim", "Laptop sleeve", "Çanta", "Elektronik", "Dizüstü bilgisayar")]
    [InlineData("Telefon şarj kablosunu buldum", "USB charging cable", "Belirtilmemiş", "Elektronik", "Telefon şarj cihazı")]
    public void AccessoriesAreIndependentItemsRatherThanTheirParent(
        string lostTitle, string foundTitle, string lostCategory, string foundCategory, string parentTitle)
    {
        var lost = Report(ReportType.Lost);
        lost.Title = lostTitle;
        lost.Category = lostCategory;
        lost.Description = "Köşesinde üçgen çıkartma, kenarı çizik";
        lost.Color = null;
        lost.Brand = null;
        var found = Report(ReportType.Found);
        found.Title = foundTitle;
        found.Category = foundCategory;
        found.Description = "Kenarında küçük yıpranma izi var";
        found.Color = null;
        found.Brand = null;
        found.OccurredAtUtc = default;
        Assert.True(CategoryCompatibility.AreCompatible(lost, found));
        Assert.InRange(MatchingService.Similarity(lost, found), OwnershipClaimRules.MinimumMatchScore, 0.6);
        found.Title = parentTitle;
        Assert.Null(MatchingService.TrySimilarity(lost, found));
    }

    [Fact]
    public void SeparateAccessoryTypesAndUnqualifiedExtrasStayIncompatible()
    {
        var lost = Report(ReportType.Lost);
        var found = Report(ReportType.Found);
        lost.Category = found.Category = "Belirtilmemiş";
        lost.Title = "Telefon kılıfı";
        found.Title = "Kamera çantası";
        Assert.Null(MatchingService.TrySimilarity(lost, found));

        lost.Title = "Telefon ve kılıfı";
        found.Title = "Telefon";
        Assert.Null(MatchingService.TrySimilarity(lost, found));
    }
}
