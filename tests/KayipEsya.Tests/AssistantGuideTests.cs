using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public class AssistantGuideTests
{
    [Fact]
    public void OwnReportsCountIsReported()
    {
        var result = AssistantGuide.Respond("Kaç bildirimim var?", 3);
        Assert.Equal("my_reports", result.Intent);
        Assert.Contains("3", result.Reply);
        Assert.Contains("/api/v1/reports/mine", result.SuggestedActions);
    }

    [Fact]
    public void LostItemGetsGuidanceNotOwnershipApproval()
    {
        var result = AssistantGuide.Respond("Kulaklığımı kaybettim", 0);
        Assert.Equal("lost_report", result.Intent);
        Assert.Contains("kanıtı değildir", result.Reply);
    }

    [Fact]
    public void FoundItemGetsSafeHandoverGuidance()
    {
        var result = AssistantGuide.Respond("Bir cüzdan buldum", 0);
        Assert.Equal("found_or_delivery", result.Intent);
        Assert.Contains("doğrulama", result.Reply);
    }

    [Fact]
    public void PhotosGetPrivacyGuidance()
    {
        var result = AssistantGuide.Respond("Fotoğraf çekebilir miyim?", 0);
        Assert.Equal("photo_help", result.Intent);
        Assert.Contains("Kişisel", result.Reply);
    }

    [Fact]
    public void VoiceTextIsSameAsAnswer()
    {
        var result = AssistantGuide.Respond("Merhaba", 0);
        Assert.Equal(result.Reply, result.SpokenText);
        Assert.Equal("help", result.Intent);
    }
}
