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
        MatchingService.Normalize(lost.Category) == MatchingService.Normalize(found.Category) &&
        MatchingService.Similarity(lost, found) >= MinimumMatchScore;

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
