using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public sealed class ClaimConversationRulesTests
{
    private static (OwnershipClaim Claim, Guid Requester, Guid Finder, Guid Stranger) Setup()
    {
        Guid requester = Guid.NewGuid(), finder = Guid.NewGuid(), stranger = Guid.NewGuid();
        var lost = new ItemReport
        {
            Id = Guid.NewGuid(), OwnerId = requester, ReportType = ReportType.Lost,
            Category = "Elektronik", Title = "Siyah JBL Kulaklık"
        };
        var found = new ItemReport
        {
            Id = Guid.NewGuid(), OwnerId = finder, ReportType = ReportType.Found,
            Category = "Kulaklık", Title = "Siyah JBL Kulaklık Bulundu"
        };
        return (new OwnershipClaim
        {
            Id = Guid.NewGuid(), RequesterId = requester,
            LostReportId = lost.Id, FoundReportId = found.Id,
            LostReport = lost, FoundReport = found,
            Status = OwnershipClaimStatus.Pending
        }, requester, finder, stranger);
    }

    [Fact]
    public void BothParticipantsCanCommunicateOnlyForActivePendingOrApprovedClaim()
    {
        var (claim, requester, finder, stranger) = Setup();
        Assert.True(ClaimConversationRules.CanRead(claim, requester));
        Assert.True(ClaimConversationRules.CanSend(claim, finder));
        Assert.False(ClaimConversationRules.CanRead(claim, stranger));
        Assert.False(ClaimConversationRules.CanSend(claim, Guid.Empty));
        claim.Status = OwnershipClaimStatus.Approved;
        Assert.True(ClaimConversationRules.CanRead(claim, requester));
        Assert.True(ClaimConversationRules.CanRead(claim, finder));
    }

    [Theory]
    [InlineData(OwnershipClaimStatus.Rejected)]
    [InlineData(OwnershipClaimStatus.Cancelled)]
    [InlineData(OwnershipClaimStatus.Delivered)]
    public void ClosedOrCompletedClaimsDoNotPermitNewMessages(OwnershipClaimStatus status)
    {
        var (claim, requester, finder, _) = Setup();
        claim.Status = status;
        Assert.False(ClaimConversationRules.CanRead(claim, requester));
        Assert.False(ClaimConversationRules.CanSend(claim, finder));
    }

    [Fact]
    public void HiddenOrResolvedReportClosesConversation()
    {
        var (claim, requester, finder, _) = Setup();
        claim.LostReport.IsHidden = true;
        Assert.False(ClaimConversationRules.CanRead(claim, requester));
        claim.LostReport.IsHidden = false;
        claim.FoundReport.IsHidden = true;
        Assert.False(ClaimConversationRules.CanRead(claim, finder));
        claim.FoundReport.IsHidden = false;
        claim.LostReport.Status = ReportStatus.Resolved;
        Assert.False(ClaimConversationRules.CanRead(claim, requester));
        claim.LostReport.Status = ReportStatus.Active;
        claim.FoundReport.Status = ReportStatus.Cancelled;
        Assert.False(ClaimConversationRules.CanSend(claim, finder));
    }

    [Fact]
    public void UnloadedReportRelationshipsFailClosed()
    {
        var claim = new OwnershipClaim { RequesterId = Guid.NewGuid() };
        Assert.False(ClaimConversationRules.CanRead(claim, claim.RequesterId));
        Assert.False(ClaimConversationRules.CanSend(claim, claim.RequesterId));
    }

    [Fact]
    public void FakedClaimantOrSameOwnerPairIsDenied()
    {
        var (claim, requester, finder, _) = Setup();
        claim.LostReport.OwnerId = finder;
        Assert.False(ClaimConversationRules.CanRead(claim, requester));
        claim.LostReport.OwnerId = requester;
        claim.FoundReport.OwnerId = requester;
        Assert.False(ClaimConversationRules.CanRead(claim, requester));
    }

    [Theory]
    [InlineData("Merhaba, kulaklık hakkında ayırt edici bir soru sorabilir miyim?", true)]
    [InlineData("  ", false)]
    [InlineData("Bana test@example.com adresinden yaz", false)]
    [InlineData("Telefonum 05321234567", false)]
    [InlineData("Alt satır\nvar", false)]
    public void SensitiveOrMalformedMessageTextIsRejected(string text, bool expected) =>
        Assert.Equal(expected, ClaimConversationRules.CanSendText(text));

    [Fact]
    public void MessagesHaveBoundedTextLength()
    {
        Assert.True(ClaimConversationRules.CanSendText(new string('A', 500)));
        Assert.False(ClaimConversationRules.CanSendText(new string('A', 501)));
        Assert.False(ClaimConversationRules.CanSendText(null));
    }
}
