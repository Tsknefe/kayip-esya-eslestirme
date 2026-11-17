using KayipEsya.Api.Models;

namespace KayipEsya.Api.Services;

// Domain rules shared by the API and tests.
public static class OwnershipClaimRules
{
    public const double MinimumMatchScore = 0.45;

    public static bool CanCreate(ItemReport lost, ItemReport found, Guid requesterId) =>
        lost.ReportType == ReportType.Lost &&
        found.ReportType == ReportType.Found &&
        lost.Status == ReportStatus.Active && !lost.IsHidden &&
        found.Status == ReportStatus.Active && !found.IsHidden &&
        lost.Id != found.Id &&
        lost.OwnerId == requesterId &&
        found.OwnerId != requesterId &&
        CategoryCompatibility.AreCompatible(lost, found) &&
        MatchingService.Similarity(lost, found) >= MinimumMatchScore;

    // Every conversation is scoped to an existing claim and its two participants.
    // No messaging on concealed or resolved reports, or after a claim closes.
    public static bool CanReadMessages(OwnershipClaim claim, Guid userId) =>
        userId == claim.RequesterId || userId == claim.FoundReport.OwnerId;

    public static bool CanSendMessages(OwnershipClaim claim, Guid userId) =>
        CanReadMessages(claim, userId) &&
        claim.RequesterId != claim.FoundReport.OwnerId &&
        claim.Status is OwnershipClaimStatus.Pending or OwnershipClaimStatus.Approved &&
        claim.LostReport.Status == ReportStatus.Active && !claim.LostReport.IsHidden &&
        claim.FoundReport.Status == ReportStatus.Active && !claim.FoundReport.IsHidden;

    public static bool CanReview(OwnershipClaim claim, Guid reviewerId) =>
        claim.Status == OwnershipClaimStatus.Pending &&
        claim.FoundReport.OwnerId == reviewerId &&
        claim.RequesterId != reviewerId &&
        claim.LostReport.Status == ReportStatus.Active && !claim.LostReport.IsHidden &&
        claim.FoundReport.Status == ReportStatus.Active && !claim.FoundReport.IsHidden;

    public static bool CanCancel(OwnershipClaim claim, Guid requesterId) =>
        claim.Status == OwnershipClaimStatus.Pending &&
        claim.RequesterId == requesterId;

    public static bool CanDeliver(OwnershipClaim claim, Guid reviewerId) =>
        claim.Status == OwnershipClaimStatus.Approved &&
        claim.ReviewerId == reviewerId &&
        claim.FoundReport.OwnerId == reviewerId &&
        claim.LostReport.Status == ReportStatus.Active && !claim.LostReport.IsHidden &&
        claim.FoundReport.Status == ReportStatus.Active && !claim.FoundReport.IsHidden;
}
