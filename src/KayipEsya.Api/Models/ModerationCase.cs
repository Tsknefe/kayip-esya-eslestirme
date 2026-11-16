namespace KayipEsya.Api.Models;

public enum ModerationTargetType { Report = 1, OwnershipClaim = 2 }
public enum ModerationReason
{
    IncorrectInformation = 1,
    InappropriateContent = 2,
    SuspectedFraud = 3,
    Other = 4
}

public enum ModerationCaseStatus { Pending = 0, Dismissed = 1, Escalated = 2 }

/// <summary>
/// Separate moderation workflow; does not change item/ownership state itself.
/// Reviewer, decision and UTC time are retained for an auditable review trail.
/// </summary>
public sealed class ModerationCase
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReporterId { get; set; }
    public ModerationTargetType TargetType { get; set; }
    public Guid TargetId { get; set; }
    public ModerationReason Reason { get; set; }
    public string Note { get; set; } = "";
    public ModerationCaseStatus Status { get; set; } = ModerationCaseStatus.Pending;
    public Guid? ReviewerId { get; set; }
    public string? ReviewNote { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAtUtc { get; set; }
}
