using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public class OwnershipClaimRulesTests
{
    private readonly Guid _lostOwner = Guid.NewGuid();
    private readonly Guid _foundOwner = Guid.NewGuid();

    private (ItemReport lost, ItemReport found) Pair()
    {
        var date = new DateTime(2026, 11, 9, 9, 0, 0, DateTimeKind.Utc);
        var lost = new ItemReport
        {
            OwnerId = _lostOwner, ReportType = ReportType.Lost,
            Category = "Kulaklık", Color = "Siyah", Brand = "Sony",
            LocationText = "Kutuphane", Title = "Kablosuz kulaklik",
            OccurredAtUtc = date
        };
        var found = new ItemReport
        {
            OwnerId = _foundOwner, ReportType = ReportType.Found,
            Category = "Kulaklık", Color = "Siyah", Brand = "Sony",
            LocationText = "Kutuphane", Title = "Kablosuz kulaklik",
            OccurredAtUtc = date
        };
        return (lost, found);
    }

    [Fact]
    public void ValidMatchAllowsClaim()
    {
        var (lost, found) = Pair();
        Assert.True(OwnershipClaimRules.CanCreate(lost, found, _lostOwner));
    }

    [Fact]
    public void CategoryCompatibleHeadphonesCanCreateAClaim()
    {
        var (lost, found) = Pair();
        found.Category = "Elektronik";
        found.Title = "Siyah kablosuz kulaklik bulundu";
        Assert.True(OwnershipClaimRules.CanCreate(lost, found, _lostOwner));
    }

    [Fact]
    public void GenericElectronicsWithoutItemEvidenceCannotCreateAClaim()
    {
        var (lost, found) = Pair();
        found.Category = "Elektronik";
        found.Title = "Bilinmeyen elektronik cihaz bulundu";
        Assert.False(OwnershipClaimRules.CanCreate(lost, found, _lostOwner));
    }

    [Fact]
    public void PrivateMessagesRequireClaimMembershipAndActiveClaim()
    {
        var (lost, found) = Pair();
        var claim = new OwnershipClaim
        {
            RequesterId = _lostOwner,
            LostReport = lost,
            FoundReport = found,
            Status = OwnershipClaimStatus.Pending
        };
        Assert.True(OwnershipClaimRules.CanSendMessages(claim, _lostOwner));
        Assert.True(OwnershipClaimRules.CanSendMessages(claim, _foundOwner));
        Assert.False(OwnershipClaimRules.CanReadMessages(claim, Guid.NewGuid()));
        Assert.False(OwnershipClaimRules.CanSendMessages(claim, Guid.NewGuid()));
        claim.Status = OwnershipClaimStatus.Approved;
        Assert.True(OwnershipClaimRules.CanSendMessages(claim, _foundOwner));
        foreach (var status in new[] { OwnershipClaimStatus.Rejected,
                 OwnershipClaimStatus.Cancelled, OwnershipClaimStatus.Delivered })
        {
            claim.Status = status;
            Assert.True(OwnershipClaimRules.CanReadMessages(claim, _lostOwner));
            Assert.False(OwnershipClaimRules.CanSendMessages(claim, _lostOwner));
            Assert.False(OwnershipClaimRules.CanSendMessages(claim, _foundOwner));
        }
    }

    [Fact]
    public void PrivateMessagesCloseOnHiddenOrResolvedReports()
    {
        var (lost, found) = Pair();
        var claim = new OwnershipClaim
        {
            RequesterId = _lostOwner,
            LostReport = lost,
            FoundReport = found
        };
        found.IsHidden = true;
        Assert.False(OwnershipClaimRules.CanSendMessages(claim, _lostOwner));
        found.IsHidden = false;
        lost.IsHidden = true;
        Assert.False(OwnershipClaimRules.CanSendMessages(claim, _foundOwner));
        lost.IsHidden = false;
        lost.Status = ReportStatus.Resolved;
        Assert.False(OwnershipClaimRules.CanSendMessages(claim, _lostOwner));
    }

    [Fact]
    public void StrangerCannotClaim()
    {
        var (lost, found) = Pair();
        Assert.False(OwnershipClaimRules.CanCreate(lost, found, Guid.NewGuid()));
    }

    [Fact]
    public void SameOwnerCannotClaim()
    {
        var (lost, found) = Pair();
        found.OwnerId = lost.OwnerId;
        Assert.False(OwnershipClaimRules.CanCreate(lost, found, _lostOwner));
    }

    [Fact]
    public void ResolvedReportCannotBeClaimed()
    {
        var (lost, found) = Pair();
        found.Status = ReportStatus.Resolved;
        Assert.False(OwnershipClaimRules.CanCreate(lost, found, _lostOwner));
    }

    [Fact]
    public void WrongCategoryCannotBeClaimed()
    {
        var (lost, found) = Pair();
        found.Category = "Telefon";
        Assert.False(OwnershipClaimRules.CanCreate(lost, found, _lostOwner));
    }

    [Fact]
    public void BroadElectronicsHeadphoneMatchCanSubmitOwnershipClaim()
    {
        var (lost, found) = Pair();
        lost.Category = "Elektronik";
        lost.Title = "Siyah JBL Kulaklık";
        lost.Brand = "JBL";
        found.Category = "Kulaklık";
        found.Title = "Siyah JBL Kulaklık Bulundu";
        found.Brand = "JBL";
        Assert.True(CategoryCompatibility.AreCompatible(lost, found));
        Assert.True(MatchingService.Similarity(lost, found) >=
            OwnershipClaimRules.MinimumMatchScore);
        Assert.True(OwnershipClaimRules.CanCreate(lost, found, _lostOwner));
        Assert.False(OwnershipClaimRules.CanCreate(lost, found, _foundOwner));
    }

    [Fact]
    public void BroadElectronicsDoesNotPermitDifferentPhysicalItemTypes()
    {
        var (lost, found) = Pair();
        lost.Category = "Elektronik";
        lost.Title = "Siyah telefon";
        lost.Brand = "JBL";
        found.Category = "Kulaklık";
        found.Title = "Siyah kulaklık";
        found.Brand = "JBL";
        Assert.False(CategoryCompatibility.AreCompatible(lost, found));
        Assert.False(OwnershipClaimRules.CanCreate(lost, found, _lostOwner));
    }

    [Fact]
    public void VagueBroadCategoryCannotBypassClaimAccessRule()
    {
        var (lost, found) = Pair();
        lost.Category = "Elektronik";
        lost.Title = "Siyah elektronik cihaz";
        found.Category = "Kulaklık";
        found.Title = "Siyah kulaklık";
        Assert.False(OwnershipClaimRules.CanCreate(lost, found, _lostOwner));
    }

    [Fact]
    public void LowScoreCannotBeClaimed()
    {
        var (lost, found) = Pair();
        found.Color = "Kirmizi";
        found.Brand = "Diger";
        found.LocationText = "Spor salonu";
        found.Title = "Farkli model";
        found.OccurredAtUtc = found.OccurredAtUtc.AddDays(10);
        Assert.False(OwnershipClaimRules.CanCreate(lost, found, _lostOwner));
    }

    [Fact]
    public void OnlyFoundOwnerCanReviewPendingClaim()
    {
        var (lost, found) = Pair();
        var claim = new OwnershipClaim
        {
            RequesterId = _lostOwner, LostReport = lost, FoundReport = found
        };
        Assert.True(OwnershipClaimRules.CanReview(claim, _foundOwner));
        Assert.False(OwnershipClaimRules.CanReview(claim, _lostOwner));
    }

    [Fact]
    public void CannotReviewAlreadyApprovedClaim()
    {
        var (lost, found) = Pair();
        var claim = new OwnershipClaim
        {
            RequesterId = _lostOwner, LostReport = lost, FoundReport = found,
            Status = OwnershipClaimStatus.Approved
        };
        Assert.False(OwnershipClaimRules.CanReview(claim, _foundOwner));
    }

    [Fact]
    public void OnlyRequesterCanCancelPendingClaim()
    {
        var claim = new OwnershipClaim { RequesterId = _lostOwner };
        Assert.True(OwnershipClaimRules.CanCancel(claim, _lostOwner));
        Assert.False(OwnershipClaimRules.CanCancel(claim, _foundOwner));
    }

    [Fact]
    public void OnlyApprovingReviewerCanDeliver()
    {
        var (lost, found) = Pair();
        var claim = new OwnershipClaim
        {
            RequesterId = _lostOwner, ReviewerId = _foundOwner,
            LostReport = lost, FoundReport = found,
            Status = OwnershipClaimStatus.Approved
        };
        Assert.True(OwnershipClaimRules.CanDeliver(claim, _foundOwner));
        Assert.False(OwnershipClaimRules.CanDeliver(claim, _lostOwner));
    }
    [Fact]
    public void HiddenReportCannotCreateOwnershipClaim()
    {
        var (lost, found) = Pair();
        found.IsHidden = true;
        Assert.False(OwnershipClaimRules.CanCreate(lost, found, _lostOwner));
        found.IsHidden = false;
        lost.IsHidden = true;
        Assert.False(OwnershipClaimRules.CanCreate(lost, found, _lostOwner));
    }

    [Fact]
    public void PendingClaimCannotBeReviewedWhileEitherReportHidden()
    {
        var (lost, found) = Pair();
        var claim = new OwnershipClaim
        {
            RequesterId = _lostOwner, LostReport = lost, FoundReport = found
        };
        Assert.True(OwnershipClaimRules.CanReview(claim, _foundOwner));
        lost.IsHidden = true;
        Assert.False(OwnershipClaimRules.CanReview(claim, _foundOwner));
        lost.IsHidden = false;
        found.IsHidden = true;
        Assert.False(OwnershipClaimRules.CanReview(claim, _foundOwner));
    }

    [Fact]
    public void ApprovedClaimCannotBeDeliveredUntilReportIsRestored()
    {
        var (lost, found) = Pair();
        var claim = new OwnershipClaim
        {
            RequesterId = _lostOwner, ReviewerId = _foundOwner,
            LostReport = lost, FoundReport = found,
            Status = OwnershipClaimStatus.Approved
        };
        Assert.True(OwnershipClaimRules.CanDeliver(claim, _foundOwner));
        found.IsHidden = true;
        Assert.False(OwnershipClaimRules.CanDeliver(claim, _foundOwner));
        found.IsHidden = false;
        lost.IsHidden = true;
        Assert.False(OwnershipClaimRules.CanDeliver(claim, _foundOwner));
        lost.IsHidden = false;
        Assert.True(OwnershipClaimRules.CanDeliver(claim, _foundOwner));
    }

}
