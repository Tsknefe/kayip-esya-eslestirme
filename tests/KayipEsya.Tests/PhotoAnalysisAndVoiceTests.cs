using KayipEsya.Api.Services;
using SkiaSharp;
using Xunit;

namespace KayipEsya.Tests;

public class PhotoColorAnalyzerTests
{
    [Theory]
    [InlineData(255, 0, 0, "Kırmızı")]
    [InlineData(0, 0, 0, "Siyah")]
    [InlineData(255, 255, 255, "Beyaz")]
    [InlineData(0, 0, 255, "Mavi")]
    public void SolidPhotoProducesExpectedPaletteLabel(int red, int green, int blue, string expected)
    {
        var path = Path.Combine(Path.GetTempPath(),
            "kayip-esya-color-" + Guid.NewGuid().ToString("N") + ".jpg");
        try
        {
            using var bitmap = new SKBitmap(40, 40);
            bitmap.Erase(new SKColor((byte)red, (byte)green, (byte)blue));
            using var image = SKImage.FromBitmap(bitmap);
            using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, 100);
            File.WriteAllBytes(path, encoded.ToArray());

            var result = PhotoColorAnalyzer.Analyze(path);
            Assert.Equal(expected, result.SuggestedColor);
            Assert.Equal(1.0, result.SampleShare);
            Assert.Equal("central_pixel_palette_v1", result.Method);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}

public class SpokenReportParserTests
{
    [Fact]
    public void RecognizesLostItemAndLocation()
    {
        var result = SpokenReportParser.Parse(
            "Siyah Sony kulaklığımı kütüphanede kaybettim.");
        Assert.Equal("Lost", result.ReportType);
        Assert.Equal("Kulaklık", result.Category);
        Assert.Equal("Siyah", result.Color);
        Assert.Equal("Sony", result.Brand);
        Assert.Equal("Kütüphane", result.LocationText);
        Assert.Contains("OccurredAt", result.MissingFields);
    }

    [Fact]
    public void RecognizesFoundItemWithoutInventingDate()
    {
        var result = SpokenReportParser.Parse("Kantinde bir anahtar buldum.");
        Assert.Equal("Found", result.ReportType);
        Assert.Equal("Anahtar", result.Category);
        Assert.Equal("Kantin", result.LocationText);
        Assert.Null(result.Color);
        Assert.Contains("OccurredAt", result.MissingFields);
    }

    [Fact]
    public void UnknownTranscriptDoesNotInventInformation()
    {
        var result = SpokenReportParser.Parse("Merhaba nasılsın");
        Assert.Null(result.ReportType);
        Assert.Null(result.Category);
        Assert.Null(result.SuggestedTitle);
        Assert.Contains("ReportType", result.MissingFields);
        Assert.Contains("LocationText", result.MissingFields);
    }
}
