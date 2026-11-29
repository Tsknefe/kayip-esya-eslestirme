using KayipEsya.Api.Models;

namespace KayipEsya.Api.Contracts;

public sealed record RegisterRequest(string Email, string DisplayName, string Password)
{
    public bool PrivacyAcknowledged { get; init; }
    public bool TermsAccepted { get; init; }
    public string? PrivacyNoticeVersion { get; init; }
    public string? PrivacyNoticeSha256 { get; init; }
    public string? TermsVersion { get; init; }
    public string? TermsSha256 { get; init; }
}
public sealed record LoginRequest(string Email, string Password);
public sealed record StudentLoginRequest(string StudentNumber, string Password);
public sealed record CreateReportRequest(
    ReportType ReportType,
    string Category,
    string Title,
    string? Description,
    string? Color,
    string? Brand,
    string LocationText,
    DateTimeOffset OccurredAt,
    double? Latitude = null,
    double? Longitude = null);
public sealed record UpdateReportStatusRequest(ReportStatus Status);

public sealed record UpdateReportIdentityRequest(
    string? Title,
    string? Brand,
    string? ExpectedTitle,
    string? ExpectedBrand);

public sealed record UpdateReportMapLocationRequest(double? Latitude, double? Longitude);
