using KayipEsya.Api.Models;

namespace KayipEsya.Api.Services;

/// <summary>
/// Security rules for a future claim-bound private conversation.
/// This step adds domain rules only. It does not persist or expose messages,
/// enable automated ownership approval, or contact either user outside the app.
/// </summary>
public static class ClaimConversationRules
{
    private static bool IsParticipant(OwnershipClaim claim, Guid userId) =>
        userId != Guid.Empty &&
        claim.LostReport is not null && claim.FoundReport is not null &&
        claim.RequesterId != Guid.Empty &&
        claim.RequesterId != claim.FoundReport.OwnerId &&
        (claim.RequesterId == userId || claim.FoundReport.OwnerId == userId);

    private static bool IsEligibleState(OwnershipClaim claim) =>
        claim.Status is OwnershipClaimStatus.Pending or OwnershipClaimStatus.Approved &&
        claim.LostReport.Status == ReportStatus.Active &&
        claim.FoundReport.Status == ReportStatus.Active &&
        !claim.LostReport.IsHidden &&
        !claim.FoundReport.IsHidden &&
        claim.LostReport.ReportType == ReportType.Lost &&
        claim.FoundReport.ReportType == ReportType.Found &&
        claim.LostReport.OwnerId == claim.RequesterId;

    public static bool CanRead(OwnershipClaim claim, Guid userId) =>
        IsParticipant(claim, userId) && IsEligibleState(claim);

    public static bool CanSend(OwnershipClaim claim, Guid userId) =>
        CanRead(claim, userId);

    public static bool CanSendText(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return false;
        string trimmed = body.Trim();
        if (trimmed.Length is < 1 or > 500) return false;
        if (trimmed.Any(char.IsControl)) return false;
        return !SensitiveContentGuard.Analyze(null, trimmed, null).RequiresReview;
    }
}
