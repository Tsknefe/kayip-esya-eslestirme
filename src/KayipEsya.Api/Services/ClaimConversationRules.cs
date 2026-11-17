using KayipEsya.Api.Models;

namespace KayipEsya.Api.Services;

/// <summary>
/// Centralized authorization for claim-scoped private messages.
/// Reading history does not grant permission to send new messages.
/// </summary>
public static class ClaimConversationRules
{
    private static bool IsParticipant(OwnershipClaim claim, Guid userId) =>
        userId != Guid.Empty &&
        claim.LostReport is not null &&
        claim.FoundReport is not null &&
        claim.RequesterId != Guid.Empty &&
        claim.FoundReport.OwnerId != Guid.Empty &&
        claim.LostReport.OwnerId == claim.RequesterId &&
        claim.RequesterId != claim.FoundReport.OwnerId &&
        claim.LostReport.ReportType == ReportType.Lost &&
        claim.FoundReport.ReportType == ReportType.Found &&
        (claim.RequesterId == userId ||
         claim.FoundReport.OwnerId == userId);

    private static bool ReportsActive(OwnershipClaim claim) =>
        claim.LostReport!.Status == ReportStatus.Active &&
        claim.FoundReport!.Status == ReportStatus.Active;

    public static bool CanRead(OwnershipClaim claim, Guid userId)
    {
        if (!IsParticipant(claim, userId)) return false;

        if (claim.LostReport!.IsHidden ||
            claim.FoundReport!.IsHidden) return false;

        return claim.Status switch
        {
            OwnershipClaimStatus.Pending or
            OwnershipClaimStatus.Approved => ReportsActive(claim),

            OwnershipClaimStatus.Rejected or
            OwnershipClaimStatus.Cancelled or
            OwnershipClaimStatus.Delivered => true,

            _ => false
        };
    }

    public static bool CanSend(OwnershipClaim claim, Guid userId) =>
        CanRead(claim, userId) &&
        (claim.Status is OwnershipClaimStatus.Pending or
                         OwnershipClaimStatus.Approved) &&
        ReportsActive(claim);

    public static bool CanSendText(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return false;
        string trimmed = body.Trim();
        if (trimmed.Length is < 2 or > 500) return false;
        if (trimmed.Any(char.IsControl)) return false;
        return !SensitiveContentGuard.Analyze(
            null, trimmed, null).RequiresReview;
    }
}