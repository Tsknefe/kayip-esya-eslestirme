using System.Net;
using System.Text;
using System.Text.Json;
using KayipEsya.Api.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace KayipEsya.Tests;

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
