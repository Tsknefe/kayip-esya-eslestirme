using KayipEsya.Api.Models;

namespace KayipEsya.Api.Contracts;

public sealed record UserResponse(Guid Id, string DisplayName);
public sealed record UserMeResponse(Guid Id, string DisplayName, string Email)
{
    public bool IsStudent { get; init; }
}
public sealed record TokenResponse(string AccessToken, string TokenType = "Bearer");
public sealed record ReportResponse(
    Guid Id, ReportType ReportType, ReportStatus Status, string Category, string Title,
    string Description, string? Color, string? Brand, string LocationText,
    DateTimeOffset OccurredAt, DateTimeOffset CreatedAt, bool IsHidden = false,
    double? Latitude = null, double? Longitude = null)
{
    public static ReportResponse From(ItemReport report) => new(
        report.Id, report.ReportType, report.Status, report.Category, report.Title,
        report.Description, report.Color, report.Brand, report.LocationText,
        new DateTimeOffset(DateTime.SpecifyKind(report.OccurredAtUtc, DateTimeKind.Utc)),
        new DateTimeOffset(DateTime.SpecifyKind(report.CreatedAtUtc, DateTimeKind.Utc)),
        report.IsHidden, report.Latitude, report.Longitude);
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

// Intentionally excludes owner identity, contact information, descriptions and hidden records.
public sealed record ReportMapPin(
    Guid Id, ReportType ReportType, string Title, string LocationText,
    double Latitude, double Longitude)
{
    public static ReportMapPin From(ItemReport r) => new(
        r.Id, r.ReportType, r.Title, r.LocationText,
        r.Latitude!.Value, r.Longitude!.Value) { Category = r.Category };

    public string Category { get; init; } = "";
}
