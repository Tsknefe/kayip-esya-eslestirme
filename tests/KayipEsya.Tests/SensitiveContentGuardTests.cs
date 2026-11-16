using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public class SensitiveContentGuardTests
{
    [Fact]
    public void OrdinaryReportHasNoFalseSensitiveFinding()
    {
        var result = SensitiveContentGuard.Analyze(
            "Siyah Samsung Kulaklik", "Siyah kilifli kulaklik kaybettim",
            "Selcuk Universitesi Kutuphane girisi");
        Assert.False(result.RequiresReview);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void EmailAddressIsReportedByCodeWithoutDisclosure()
    {
        var result = SensitiveContentGuard.Analyze(
            "Kulaklik", "Bana ada.ornek@example.com adresinden ulasin", "Kutuphane");
        Assert.True(result.RequiresReview);
        Assert.Contains(result.Warnings, x => x.Field == "description" && x.Code == "possible_email");
        Assert.DoesNotContain("ada.ornek", System.Text.Json.JsonSerializer.Serialize(result));
    }

    [Theory]
    [InlineData("Beni 0532 123 45 67 arayin")]
    [InlineData("Beni +90 532 123 45 67 arayin")]
    public void MobilePhoneIsReportedWithoutEchoingNumber(string text)
    {
        var result = SensitiveContentGuard.Analyze("Kamera", text, "Kantin");
        Assert.Contains(result.Warnings, x => x.Code == "possible_phone");
        Assert.DoesNotContain("0532", System.Text.Json.JsonSerializer.Serialize(result));
    }

    [Fact]
    public void ValidTurkishIdentityChecksumIsRecognized()
    {
        Assert.True(SensitiveContentGuard.IsTurkishIdentityNumber("10000000146"));
        Assert.False(SensitiveContentGuard.IsTurkishIdentityNumber("10000000147"));
        var detected = SensitiveContentGuard.Analyze("Kimlik", "10000000146", "Bina A");
        Assert.Contains(detected.Warnings, x => x.Code == "possible_tckn");
        var ignored = SensitiveContentGuard.Analyze("Kimlik", "10000000147", "Bina A");
        Assert.DoesNotContain(ignored.Warnings, x => x.Code == "possible_tckn");
    }

    [Fact]
    public void EmptyOrNullInputsNeverLeakOrThrow()
    {
        var result = SensitiveContentGuard.Analyze(null, "", " ");
        Assert.False(result.RequiresReview);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void LongTextIsBounded()
    {
        var text = new string('x', 15000) + " ada@example.com";
        var result = SensitiveContentGuard.Analyze("Kulaklik", text, "Kutuphane");
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void FindingsAreGroupedByFieldWithoutRawData()
    {
        var result = SensitiveContentGuard.Analyze(
            "yaz@example.com", "Beni 0532 123 45 67 arayin", "Kutuphane");
        Assert.Equal(2, result.Warnings.Length);
        Assert.Contains(result.Warnings, x => x.Field == "title");
        Assert.Contains(result.Warnings, x => x.Field == "description");
    }
}
