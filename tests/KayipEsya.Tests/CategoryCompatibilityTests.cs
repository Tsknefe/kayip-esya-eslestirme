using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public sealed class CategoryCompatibilityTests
{
    private static ItemReport Report(string category, string title, ReportType type = ReportType.Lost) =>
        new()
        {
            ReportType = type, Category = category, Title = title,
            Color = "Siyah", Brand = "JBL", LocationText = "Selçuk Üniversitesi Kütüphane",
            OccurredAtUtc = new DateTime(2026, 11, 15, 11, 0, 0, DateTimeKind.Utc)
        };

    [Theory]
    [InlineData("Elektronik", "Siyah JBL Kulaklık", "Kulaklık", "Siyah JBL kulaklık bulundu")]
    [InlineData("Kulaklık", "Kulaklığımı kaybettim", "Elektronik Cihazlar", "Siyah kulaklık bulundu")]
    [InlineData("KULAKLIK", "Kulaklık", "Elektronik", "Bluetooth kulaklığı")]
    [InlineData("Elektronik", "AirPods kulaklık", "Kulaklık", "AirPods")]
    [InlineData("Kişisel Eşyalar", "Siyah cüzdanımı kaybettim", "Cüzdan", "Siyah cüzdan")]
    [InlineData("Elektronik", "iPhone telefon bulundu", "Telefon", "Siyah telefon")]
    [InlineData("Elektronik", "Siyah kablosuz Mouse", "Elektronik", "Logitech bilgisayar faresi")]
    [InlineData("Bilinmiyor", "Faremden", "", "Computer mouse")]
    [InlineData("Electronics", "Kablosuz maus", "Fare", "Mouse")]
    [InlineData("Elektronik", "Klavyesini buldum", "Keyboard", "Computer keyboard")]
    [InlineData("Kişisel Eşyalar", "Gözlüğümü kaybettim", "Glasses", "Eyeglasses")]
    [InlineData("Elektronik", "USB belleğimi kaybettim", "USB Bellek", "Flash drive")]
    [InlineData("Kişisel Eşyalar", "Şemsiyemi kaybettim", "Umbrella", "Umbrella")]
    [InlineData("Elektronik", "Telefon şarj cihazımı kaybettim", "Charger", "Phone charger")]
    [InlineData("Telefon Kılıfı", "Siyah kılıfımı kaybettim", "Belirtilmemiş", "Black phone case")]
    public void SpecificItemsMatchLegacyBroadCategoriesWithExplicitTypeEvidence(
        string ca, string ta, string cb, string tb)
    {
        Assert.True(CategoryCompatibility.AreCompatible(ca, ta, cb, tb));
        Assert.True(CategoryCompatibility.AreCompatible(cb, tb, ca, ta));
        Assert.True(MatchingService.Similarity(
            Report(ca, ta), Report(cb, tb, ReportType.Found)) > 0);
    }

    [Theory]
    [InlineData("Elektronik", "Samsung telefon", "Kulaklık", "JBL kulaklık")]
    [InlineData("Elektronik", "Elektronik eşya", "Kulaklık", "Siyah kulaklık")]
    [InlineData("Elektronik", "Siyah telefon ve kulaklık", "Kulaklık", "Siyah kulaklık")]
    [InlineData("Kulaklık", "JBL kulaklık", "Telefon", "iPhone telefon")]
    [InlineData("Elektronik", "Siyah JBL kulaklık", "Elektronik", "Samsung telefon")]
    [InlineData("Elektronik", "Kulaklık kutusu", "Kulaklık", "Kulaklık")]
    [InlineData("Kişisel Eşya", "Siyah cüzdan", "Kulaklık", "Siyah JBL kulaklık")]
    [InlineData("Elektronik", "Siyah kulaklık", "Kulaklık", "Siyah telefon")]
    [InlineData("Elektronik", "Siyah kulaklık", "Kulaklık", "Kulaklık ve telefon")]
    [InlineData("Elektronik", "Telefon", "Kişisel Eşya", "Çanta")]
    [InlineData("Elektronik", "Logitech bilgisayar faresi", "Elektronik", "Logitech bilgisayar")]
    [InlineData("Elektronik", "Kablosuz mouse", "Elektronik", "Mouse pad")]
    [InlineData("Telefon", "Telefon kılıfını buldum", "Telefon", "Telefon")]
    [InlineData("Diğer", "Kulaklık kutusunu buldum", "Diğer", "Headphones")]
    [InlineData("Diğer", "Laptop çantasında", "Diğer", "Laptop")]
    [InlineData("Diğer", "Camera bag", "Diğer", "Camera")]
    [InlineData("Elektronik", "Laptop charger", "Elektronik", "Laptop")]
    [InlineData("Termos", "Mavi termos", "Matara", "Mavi matara")]
    [InlineData("Elektronik", "Hesap makinesi", "Elektronik", "Bilgisayar")]
    [InlineData("Diğer", "Ceviz kalimba kutusu", "Diğer", "Ceviz kalimba")]
    public void DistinctOrUncertainItemTypesDoNotCreateCrossCategoryMatches(
        string ca, string ta, string cb, string tb)
    {
        Assert.False(CategoryCompatibility.AreCompatible(ca, ta, cb, tb));
        Assert.Equal(0, MatchingService.Similarity(
            Report(ca, ta), Report(cb, tb, ReportType.Found)));
    }

    [Theory]
    [InlineData("Elektronik", "Siyah kulaklık", "Elektronik", "Bluetooth kulaklık", true)]
    [InlineData("Elektronik", "Bilinmeyen cihaz", "Elektronik", "Bilinmeyen elektronik", false)]
    [InlineData("Elektronik", "Bilinmeyen cihaz", "Elektronik", "Kulaklık", false)]
    [InlineData("Diğer", "Siyah eşya", "Diğer", "Beyaz eşya", false)]
    [InlineData("Elektronik", "Siyah eşya", "Diğer", "Siyah eşya", false)]
    public void LegacyMatchingIsConservative(
        string ca, string ta, string cb, string tb, bool expected)
    {
        Assert.Equal(expected, CategoryCompatibility.AreCompatible(ca, ta, cb, tb));
    }

    [Theory]
    [InlineData("Siyah JBL Kulaklık", "Kulaklık")]
    [InlineData("Samsung telefonumu kaybettim", "Telefon")]
    [InlineData("Siyah laptop", "Bilgisayar")]
    [InlineData("Çantamı kaybettim", "Çanta")]
    [InlineData("Logitech bilgisayar faresi", "Fare")]
    [InlineData("Computer mouse", "Fare")]
    [InlineData("Bilimsel hesap makinesi", "Hesap Makinesi")]
    [InlineData("Scientific calculator", "Hesap Makinesi")]
    [InlineData("Mavi termos", "Termos")]
    [InlineData("Water bottle", "Matara")]
    [InlineData("Telefonumun kılıfını kaybettim", "Telefon Kılıfı")]
    [InlineData("Mause pad", "Fare Altlığı")]
    [InlineData("Bilgisayar çantamı kaybettim", "Laptop Çantası")]
    [InlineData("Telefon şarj kablosunu buldum", "Şarj Kablosu")]
    [InlineData("Kulaklık kılıfı", "Kulaklık Kutusu")]
    public void ClearTitleGetsAdvisorySuggestion(string title, string expected)
    {
        var suggestion = CategoryCompatibility.SuggestFromTitle(title);
        Assert.Equal("suggestion", suggestion.Code);
        Assert.Equal(expected, suggestion.Category);
        Assert.True(suggestion.RequiresConfirmation);
    }

    [Theory]
    [InlineData("JBL siyah cihaz")]
    [InlineData("Samsung şarj kutusu")]
    [InlineData("Tek başına kutusu")]
    [InlineData("Telefon ve kılıfı")]
    public void AmbiguousOrAccessoryTitlesNeverGetAutoCategory(string title)
    {
        var suggestion = CategoryCompatibility.SuggestFromTitle(title);
        Assert.Null(suggestion.Category);
        Assert.True(suggestion.RequiresConfirmation);
    }

    [Fact]
    public void MultipleDifferentObjectsCannotProduceSpecificSuggestion()
    {
        var suggestion = CategoryCompatibility.SuggestFromTitle("Kulaklık ve telefon");
        Assert.Equal("ambiguous", suggestion.Code);
        Assert.Null(suggestion.Category);
    }

    [Fact]
    public void NoPersistenceAndNoClaimsOfImageVerification()
    {
        var report = Report("Elektronik", "Siyah JBL kulaklık");
        var suggestion = CategoryCompatibility.SuggestFromTitle(report.Title);
        Assert.Equal("Elektronik", report.Category);
        Assert.True(suggestion.RequiresConfirmation);
        Assert.DoesNotContain("fotoğraf doğrulandı", suggestion.Note);
    }

    [Fact]
    public void SameReportTypeIsNeverConsideredAMatch()
    {
        var a = Report("Kulaklık", "Siyah kulaklık");
        var b = Report("Elektronik", "Siyah JBL kulaklık");
        Assert.True(CategoryCompatibility.AreCompatible(a,b));
        Assert.Equal(0, MatchingService.Similarity(a,b));
    }
}
