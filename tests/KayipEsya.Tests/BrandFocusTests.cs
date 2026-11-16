using System.Net;
using System.Text;
using System.Text.Json;
using KayipEsya.Api.Services;
using Microsoft.Extensions.Configuration;
using SkiaSharp;
using Xunit;

namespace KayipEsya.Tests;

[Collection("Local AI model inference")]
public sealed class BrandFocusTests
{
    [Theory]
    [InlineData(0.1, 0.2, 0.4, 0.5, true)]
    [InlineData(0.0, 0.0, 1.0, 1.0, true)]
    [InlineData(0.95, 0.1, 0.10, 0.2, false)]
    [InlineData(-0.1, 0.1, 0.2, 0.2, false)]
    [InlineData(0.1, 0.1, 0.0, 0.2, false)]
    [InlineData(double.NaN, 0.1, 0.2, 0.2, false)]
    public void CropBoundsAreChecked(double x, double y, double w, double h, bool valid)
    {
        Assert.Equal(valid, PhotoBrandFocus.IsValid(new(x,y,w,h)));
    }

    [Fact]
    public void CroppingRemovesPixelsOutsideOfChosenLogoRegion()
    {
        string file = Path.Combine(Path.GetTempPath(),
            "kayipesya-brand-" + Guid.NewGuid().ToString("N") + ".jpg");
        try
        {
            using (var original = new SKBitmap(200, 100))
            {
                using var canvas = new SKCanvas(original);
                canvas.Clear(SKColors.Red);
                using var blue = new SKPaint { Color = SKColors.Blue };
                canvas.DrawRect(new SKRect(100,0,200,100), blue);
                using var jpeg = original.Encode(SKEncodedImageFormat.Jpeg,95);
                File.WriteAllBytes(file, jpeg.ToArray());
            }
            var crop = PhotoBrandFocus.CreateFocusedJpeg(
                file, new(0,0,0.4,1));
            using var focused = SKBitmap.Decode(crop);
            Assert.NotNull(focused);
            var pixel = focused.GetPixel(focused.Width/2,focused.Height/2);
            Assert.True(pixel.Red > 150);
            Assert.True(pixel.Blue < 50);
        }
        finally { if (File.Exists(file)) File.Delete(file); }
    }

    [Theory]
    [InlineData("{\"brand\":\"JBL\",\"evidence\":\"visible_logo\"}", "JBL")]
    [InlineData("{\"brand\":\"JBL\",\"evidence\":\"readable_brand_text\"}", "JBL")]
    [InlineData("{\"brand\":\"Samsung\",\"evidence\":\"none\"}", null)]
    [InlineData("{\"brand\":\"Unlisted\",\"evidence\":\"visible_logo\"}", null)]
    public async Task StrictBrandOutputNeverAcceptsGuessesWithoutLogo(
        string modelJson, string? expected)
    {
        var handler = new BrandHandler(modelJson);
        var service = new LocalAiService(new HttpClient(handler),
            new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string,string?>
                {
                    ["LocalAi:Enabled"]="true",
                    ["LocalAi:BaseUrl"]="http://127.0.0.1:11434/",
                    ["LocalAi:VisionModel"]="gemma3:4b"
                }).Build());
        var result = await service.InspectBrandFocusAsync(new byte[120], CancellationToken.None);
        Assert.Equal(expected, result.Brand);
        Assert.True(result.RequiresReview);
        Assert.Equal("ollama_brand_focus_v1", result.Method);
        if (expected is null) Assert.Equal("unverified",result.Evidence);
        Assert.Equal("http://127.0.0.1:11434/api/chat",handler.Url);
        Assert.DoesNotContain("rawText", JsonSerializer.Serialize(result));
    }

    [Fact]
    public async Task AIExtraTextAndEvidenceFieldsAreRejected()
    {
        var handler = new BrandHandler("{\"brand\":\"JBL\",\"evidence\":\"visible_logo\",\"rawText\":\"private\"}");
        var settings = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string,string?> {["LocalAi:Enabled"]="true",
                ["LocalAi:BaseUrl"]="http://127.0.0.1:11434/"}).Build();
        var model = new LocalAiService(new HttpClient(handler),settings);
        await Assert.ThrowsAsync<InvalidDataException>(
            () => model.InspectBrandFocusAsync(new byte[128],CancellationToken.None));
    }

    private sealed class BrandHandler(string response) : HttpMessageHandler
    {
        public string Url { get; private set; } = "";
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,CancellationToken ct)
        {
            Url=request.RequestUri?.ToString() ?? "";
            var result = JsonSerializer.Serialize(new
            { message=new {role="assistant",content=response} });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content=new StringContent(result,Encoding.UTF8,"application/json") });
        }
    }
}
