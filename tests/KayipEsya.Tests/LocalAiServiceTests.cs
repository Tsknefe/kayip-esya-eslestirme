using System.Net;
using System.Text;
using System.Text.Json;
using KayipEsya.Api.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace KayipEsya.Tests;

[Collection("Local AI model inference")]
public sealed class LocalAiServiceTests
{
    private static IConfiguration Settings(bool enabled, string? url = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["LocalAi:Enabled"] = enabled ? "true" : "false",
                ["LocalAi:BaseUrl"] = url ?? "http://127.0.0.1:11434/",
                ["LocalAi:ChatModel"] = "gemma3:4b",
                ["LocalAi:VisionModel"] = "gemma3:4b"
            }).Build();

    [Fact]
    public async Task DisabledModelPreservesRuleBasedAssistantWithoutNetworkRequest()
    {
        var handler = new FakeHandler("{}");
        var service = new LocalAiService(new HttpClient(handler), Settings(false));
        var response = await service.ReplyAsync(
            "Kulaklığımı kaybettim.", 2, CancellationToken.None);

        Assert.False(response.AiUsed);
        Assert.Equal("lost_report", response.Intent);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task EnabledChatUsesOnlyLocalOllamaAndReturnsSpeechReadyText()
    {
        var handler = new FakeHandler(
            JsonSerializer.Serialize(new { reply = "Eşyayı güvenlik birimine teslim et." }));
        var service = new LocalAiService(new HttpClient(handler), Settings(true));

        var response = await service.ReplyAsync(
            "Bir çanta buldum.", 0, CancellationToken.None);

        Assert.True(response.AiUsed);
        Assert.Equal(response.Reply, response.SpokenText);
        Assert.Contains("güvenlik", response.Reply);
        Assert.Equal(1, handler.CallCount);
        Assert.Equal("http://127.0.0.1:11434/api/chat", handler.LastUrl);
        Assert.Contains("gemma3:4b", handler.LastRequestBody);
    }

    [Fact]
    public async Task VisionSuggestionIsStrictlyAllowlisted()
    {
        var handler = new FakeHandler(JsonSerializer.Serialize(new
        {
            category = "Kulaklık",
            color = "Siyah",
            brand = "MADE_UP_PRIVATE_DETAIL"
        }));
        var service = new LocalAiService(new HttpClient(handler), Settings(true));

        var result = await service.RecognizeAsync(new byte[100], CancellationToken.None);

        Assert.Equal("Kulaklık", result.Category);
        Assert.Equal("Siyah", result.Color);
        Assert.Null(result.Brand);
        Assert.True(result.RequiresReview);
        Assert.Contains("\"images\"", handler.LastRequestBody);
    }

    [Theory]
    [InlineData("Termos", "Termos")]
    [InlineData("vacuum flask", "Termos")]
    [InlineData("water bottle", "Matara")]
    [InlineData("Matara", "Matara")]
    [InlineData("Hesap Makinesi", "Hesap Makinesi")]
    [InlineData("scientific calculator", "Hesap Makinesi")]
    [InlineData("Diğer", null)]
    [InlineData("Termos ve Matara", null)]
    [InlineData("unapproved arbitrary detail", null)]
    [InlineData(null, null)]
    public async Task ExpandedVisionVocabularyIsConservative(string? raw, string? expected)
    {
        var handler = new FakeHandler(JsonSerializer.Serialize(new
        { category = raw, color = "Mavi", brand = (string?)null }));
        using var client = new HttpClient(handler);
        var service = new LocalAiService(client, Settings(true));
        var result = await service.RecognizeAsync(new byte[100], CancellationToken.None);
        Assert.Equal(expected, result.Category);
        Assert.True(result.RequiresReview);
        using var request = JsonDocument.Parse(handler.LastRequestBody);
        string prompt = request.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
        Assert.Contains("Termos", prompt);
        Assert.Contains("Hesap Makinesi", prompt);
        Assert.Contains("use null", prompt);
        Assert.Contains("Never invent a brand", prompt);
    }

    [Fact]
    public async Task VisionUsesExactMeasuredDPromptAndKeepsAbstentionAdvisory()
    {
        var handler = new FakeHandler("{\"category\":null,\"color\":null,\"brand\":null}");
        using var client = new HttpClient(handler);
        var service = new LocalAiService(client, Settings(true));
        var result = await service.RecognizeAsync(new byte[100], CancellationToken.None);
        Assert.Null(result.Category);
        Assert.Null(result.Color);
        Assert.Null(result.Brand);
        Assert.True(result.RequiresReview);
        Assert.Equal(1, handler.CallCount);
        using var request = JsonDocument.Parse(handler.LastRequestBody);
        var body = request.RootElement;
        var messages = body.GetProperty("messages");
        string prompt = messages[0].GetProperty("content").GetString()!;
        string digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(prompt))).ToLowerInvariant();
        Assert.Equal("e955e003f855398e0dab7f80225d0aa912800daea5b84ca6ff66655659cccd64", digest);
        Assert.Equal("Bu görseldeki eşyanın kategorisini, baskın rengini ve yalnızca açıkça görünen markasını JSON olarak öner.", messages[1].GetProperty("content").GetString());
        Assert.Equal("gemma3:4b", body.GetProperty("model").GetString());
        Assert.Equal("json", body.GetProperty("format").GetString());
        Assert.False(body.GetProperty("stream").GetBoolean());
        Assert.Equal(0, body.GetProperty("options").GetProperty("temperature").GetInt32());
        Assert.Equal(180, body.GetProperty("options").GetProperty("num_predict").GetInt32());
    }

    [Fact]
    public async Task NonLoopbackModelUrlIsRejectedWithoutContactingIt()
    {
        var handler = new FakeHandler("{}");
        var service = new LocalAiService(
            new HttpClient(handler), Settings(true, "https://remote.example/api/"));

        var response = await service.ReplyAsync(
            "Cüzdanımı kaybettim.", 0, CancellationToken.None);
        Assert.False(response.AiUsed);
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            _ = await service.RecognizeAsync(new byte[100], CancellationToken.None);
        });
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task InvalidModelResponseFallsBackToOriginalGuide()
    {
        var handler = new FakeHandler("not a json object");
        var service = new LocalAiService(new HttpClient(handler), Settings(true));
        var response = await service.ReplyAsync(
            "Anahtarımı kaybettim.", 0, CancellationToken.None);
        Assert.False(response.AiUsed);
        Assert.Equal("lost_report", response.Intent);
    }

    [Fact]
    public async Task InventedSmsCapabilityIsRejectedAndReturnsVerifiedGuide()
    {
        var handler = new FakeHandler("Bildirim size SMS ile gonderildi.");
        var service = new LocalAiService(new HttpClient(handler), Settings(true));

        var response = await service.ReplyAsync(
            "Kulakligimi kaybettim.", 0, CancellationToken.None);

        Assert.False(response.AiUsed);
        Assert.Equal("lost_report", response.Intent);
        Assert.DoesNotContain("SMS", response.Reply, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task LostOwnerCannotBeToldToApproveClaimsOrDeliverItems()
    {
        var handler = new FakeHandler(JsonSerializer.Serialize(new
        {
            reply = "Kayıp eşya bildirimi açın. Sahiplik talebi geldiğinde onaylayın ve teslimat yapın."
        }));
        var service = new LocalAiService(new HttpClient(handler), Settings(true));

        var result = await service.ReplyAsync(
            "Kulakligimi kutuphanede kaybettim.", 0, CancellationToken.None);

        Assert.False(result.AiUsed);
        Assert.Equal("lost_report", result.Intent);
        Assert.DoesNotContain("teslimat yapın", result.Reply, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("eşleşme", result.Reply);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task FinderMayBeToldToReviewVerifiedOwnershipClaim()
    {
        var handler = new FakeHandler(JsonSerializer.Serialize(new
        {
            reply = "Bulduğunuz eşyayı kaydedin. Sahiplik talebini doğruladıktan sonra onaylayın ve teslim edin."
        }));
        var service = new LocalAiService(new HttpClient(handler), Settings(true));

        var result = await service.ReplyAsync(
            "Bir kulaklik buldum.", 0, CancellationToken.None);

        Assert.True(result.AiUsed);
        Assert.Contains("onaylayın", result.Reply);
    }

    [Fact]
    public async Task BusyModelFailsFastWithoutRunningConcurrentInference()
    {
        var handler = new BlockingHandler();
        var service = new LocalAiService(new HttpClient(handler), Settings(true));
        var first = service.ReplyAsync(
            "Kulakligimi kaybettim.", 0, CancellationToken.None);
        try
        {
            await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5),
                TestContext.Current.CancellationToken);
            var second = await service.ReplyAsync(
                "Anahtarimi kaybettim.", 0, CancellationToken.None);

            Assert.False(second.AiUsed);
            Assert.Equal("lost_report", second.Intent);
            Assert.Equal(1, handler.CallCount);
        }
        finally
        {
            handler.Release.TrySetResult(true);
        }
        var firstResponse = await first.WaitAsync(TimeSpan.FromSeconds(5),
            TestContext.Current.CancellationToken);
        Assert.True(firstResponse.AiUsed);
    }

    [Theory]
    [InlineData("PrivacyConsent:EnableDraftApi", "true")]
    [InlineData("PrivacyConsent:EnableDraftWrites", "true")]
    [InlineData("PrivacyConsent:RequireApprovedProcessing", "true")]
    [InlineData("PrivacyConsent:RequireApprovedProcessing", "invalid")]
    public async Task RestrictedPhotoModeNeverContactsVisionModel(string key, string value)
    {
        var settings = Settings(true);
        settings[key] = value;
        var handler = new FakeHandler("{}");
        using var client = new HttpClient(handler);
        var service = new LocalAiService(client, settings);
        Assert.True(service.PhotoProcessingBlocked);
        var ct = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RecognizeAsync(new byte[100], ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.InspectBrandFocusAsync(new byte[100], ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ScanPrivacyAsync(new byte[100], ct));
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public void ExplicitlyDisabledPrivacyFlagsRetainLegacyPreview()
    {
        var settings = Settings(true);
        settings["PrivacyConsent:EnableDraftApi"] = "false";
        settings["PrivacyConsent:EnableDraftWrites"] = "false";
        settings["PrivacyConsent:RequireApprovedProcessing"] = "false";
        Assert.False(PrivacyPhotoProcessingBoundary.Blocks(settings));
    }

    private sealed class BlockingHandler : HttpMessageHandler
    {
        public TaskCompletionSource<bool> Started { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int CallCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            Started.TrySetResult(true);
            await Release.Task.WaitAsync(cancellationToken);
            string body = JsonSerializer.Serialize(new
            {
                message = new { role = "assistant", content = "{\"reply\":\"Kayip esya bildirimi olusturun.\"}" },
                done = true
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class FakeHandler(string modelContent) : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public string LastUrl { get; private set; } = "";
        public string LastRequestBody { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            LastUrl = request.RequestUri?.ToString() ?? "";
            LastRequestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            string body = JsonSerializer.Serialize(new
            {
                message = new { role = "assistant", content = modelContent },
                done = true
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        }
    }
}
