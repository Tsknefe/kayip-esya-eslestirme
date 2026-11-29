namespace KayipEsya.Api.Models;

public enum StudentApplicationStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2
}

public sealed class StudentApplication
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string StudentNumber { get; set; } = "";
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string? PasswordHash { get; set; }

    public StudentApplicationStatus Status { get; set; }
        = StudentApplicationStatus.Pending;

    public string PrivacyNoticeVersion { get; set; } = "";
    public string PrivacyNoticeSha256 { get; set; } = "";
    public string TermsVersion { get; set; } = "";
    public string TermsSha256 { get; set; } = "";

    public DateTime PrivacyAcknowledgedAtUtc { get; set; }
    public DateTime TermsAcceptedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; }
        = DateTime.UtcNow;

    public Guid? ReviewedByUserId { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public string? DecisionReasonCode { get; set; }
    public Guid? ApprovedUserId { get; set; }
}

public sealed class RegistrationLegalAcceptance
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }

    public string PrivacyNoticeVersion { get; set; } = "";
    public string PrivacyNoticeSha256 { get; set; } = "";
    public string TermsVersion { get; set; } = "";
    public string TermsSha256 { get; set; } = "";

    public DateTime PrivacyAcknowledgedAtUtc { get; set; }
    public DateTime TermsAcceptedAtUtc { get; set; }

    public DateTime RecordedAtUtc { get; set; }
        = DateTime.UtcNow;
}