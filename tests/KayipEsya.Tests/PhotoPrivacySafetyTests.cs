using System.Net;
using System.Text;
using System.Text.Json;
using KayipEsya.Api.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace KayipEsya.Tests;

[Collection("Local AI model inference")]
public sealed class PhotoPrivacySafetyTests
{
    private const string Empty = """
        {"identityDocument":false,"studentCard":false,"personFace":false,
         "qrCode":false,"barcode":false,"personalText":false,
         "paymentCard":false,"licensePlate":false}
        """;

    [Fact]
    public void NoFindingsStillRequiresReviewNeverCertifiesSafety()
    {
        var result = PhotoPrivacySafety.FromModelJson(Empty);
        Assert.True(result.RequiresReview);
        Assert.False(result.PotentialRiskDetected);
        Assert.Equal("no_obvious_risk_detected", result.Status);
        Assert.Empty(result.Warnings);
        Assert.DoesNotContain("guvenlidir", result.Note);
    }

    [Fact]
    public void IdentityAndQrFindingReturnOnlyApprovedCodes()
    {
        var input = Empty.Replace("\"identityDocument\":false", "\"identityDocument\":true")
            .Replace("\"qrCode\":false", "\"qrCode\":true");
        var result = PhotoPrivacySafety.FromModelJson(input);
        Assert.True(result.RequiresReview);
        Assert.True(result.PotentialRiskDetected);
        Assert.Equal("potential_risk", result.Status);
        Assert.Equal(new[] { "identity_document", "qr_code" },
            result.Warnings.Select(w => w.Code).ToArray());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"identityDocument\": \"false\"}")]
    [InlineData("[]")]
    [InlineData("invalid json")]
    public void MissingOrInvalidModelResultIsNeverTreatedAsNoRisk(string input)
    {
        Assert.ThrowsAny<Exception>(() => PhotoPrivacySafety.FromModelJson(input));
    }

    [Fact]
    public void UnexpectedFreeTextCannotBeReflectedToUser()
    {
        var input = Empty.TrimEnd().TrimEnd('}') + ",\"privateText\":\"12345678901\"}";
        Assert.Throws<InvalidDataException>(() => PhotoPrivacySafety.FromModelJson(input));
    }

    [Fact]
    public async Task PrivacyModelUsesLoopbackAndCannotEchoInjectedPrivateString()
    {
        var privateValue = "secret-person@example.com";
        var output = Empty.Replace("\"personalText\":false", "\"personalText\":true");
        var handler = new FakeHandler(output);
        var settings = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["LocalAi:Enabled"] = "true",
                ["LocalAi:BaseUrl"] = "http://127.0.0.1:11434/",
                ["LocalAi:VisionModel"] = "gemma3:4b"
            }).Build();

        var model = new LocalAiService(new HttpClient(handler), settings);
        var assessment = await model.ScanPrivacyAsync(
            Encoding.UTF8.GetBytes(privateValue.PadRight(70, ' ')), CancellationToken.None);

        Assert.Equal("http://127.0.0.1:11434/api/chat", handler.Url);
        Assert.DoesNotContain(privateValue, JsonSerializer.Serialize(assessment));
        Assert.Contains(assessment.Warnings, w => w.Code == "personal_text");
        Assert.True(assessment.RequiresReview);
        Assert.Equal(1, handler.RequestCount);
    }

    private sealed class FakeHandler(string modelContent) : HttpMessageHandler
    {
        public string Url { get; private set; } = "";
        public int RequestCount { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Url = request.RequestUri?.ToString() ?? "";
            RequestCount++;
            var body = JsonSerializer.Serialize(new {
                message = new { role = "assistant", content = modelContent }
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }
}
