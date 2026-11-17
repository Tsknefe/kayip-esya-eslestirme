using KayipEsya.Api.Models;

namespace KayipEsya.Api.Contracts;

public sealed record UserResponse(Guid Id, string DisplayName);
public sealed record UserMeResponse(Guid Id, string DisplayName, string Email);
public sealed record TokenResponse(string AccessToken, string TokenType = "Bearer");
public sealed record ReportResponse(
    Guid Id, ReportType ReportType, ReportStatus Status, string Category, string Title,
    string Description, string? Color, string? Brand, string LocationText,
    DateTimeOffset OccurredAt, DateTimeOffset CreatedAt, bool IsHidden = false)
{
    public static ReportResponse From(ItemReport report) => new(
        report.Id, report.ReportType, report.Status, report.Category, report.Title,
        report.Description, report.Color, report.Brand, report.LocationText,
        new DateTimeOffset(DateTime.SpecifyKind(report.OccurredAtUtc, DateTimeKind.Utc)),
        new DateTimeOffset(DateTime.SpecifyKind(report.CreatedAtUtc, DateTimeKind.Utc)), report.IsHidden);
}
public sealed record MatchPreview(
    Guid Id, ReportType ReportType, string Category, string Title,
    string? Color, string? Brand, string LocationText, DateTimeOffset OccurredAt)
{
    // Owner identity and contact details are intentionally NOT included.
    public static MatchPreview From(ItemReport report) => new(
        report.Id, report.ReportType, report.Category, report.Title,
        report.Color, report.Brand, report.LocationText,
        new DateTimeOffset(DateTime.SpecifyKind(report.OccurredAtUtc, DateTimeKind.Utc)));
}
public sealed record MatchResponse(double Score, MatchPreview Candidate);
public sealed record HybridMatchResponse(
    double Score,
    double TextScore,
    double? ImageScore,
    bool PhotoUsed,
    MatchPreview Candidate,
    string PhotoReviewCode);
