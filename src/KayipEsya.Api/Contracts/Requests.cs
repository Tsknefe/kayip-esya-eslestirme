using KayipEsya.Api.Models;

namespace KayipEsya.Api.Contracts;

public sealed record RegisterRequest(string Email, string DisplayName, string Password);
public sealed record LoginRequest(string Email, string Password);
public sealed record CreateReportRequest(
    ReportType ReportType,
    string Category,
    string Title,
    string? Description,
    string? Color,
    string? Brand,
    string LocationText,
    DateTimeOffset OccurredAt);
public sealed record UpdateReportStatusRequest(ReportStatus Status);

public sealed record UpdateReportIdentityRequest(
    string? Title,
    string? Brand,
    string? ExpectedTitle,
    string? ExpectedBrand);
