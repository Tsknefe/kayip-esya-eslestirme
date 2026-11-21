using System.Globalization;
using KayipEsya.Api.Models;

namespace KayipEsya.Api.Services;

/// <summary>
/// Server-side search filters. DB visibility is always authoritative; never
/// return owner IDs, descriptions, contact details, or hidden/resolved records.
/// No database schema change is required for these filters.
/// </summary>
public sealed record ReportSearchFilters(
    string? Query,
    string? Category,
    string? Brand,
    string? Color,
    string? Location,
    ReportType? Kind,
    DateTime? FromUtc,
    DateTime? UntilExclusiveUtc,
    int Limit)
{
    public bool HasStructuredFilters =>
        Category is not null || Brand is not null || Color is not null ||
        Location is not null || Kind is not null ||
        FromUtc is not null || UntilExclusiveUtc is not null;

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static bool TryCreate(
        string? q, string? category, string? brand, string? color,
        string? location, string? reportType, string? from, string? to, int limit,
        out ReportSearchFilters filters, out string error)
    {
        filters = default!;
        error = "Arama filtreleri gecersiz.";
        q = TrimOrNull(q);
        category = TrimOrNull(category);
        brand = TrimOrNull(brand);
        color = TrimOrNull(color);
        location = TrimOrNull(location);
        reportType = TrimOrNull(reportType);
        from = TrimOrNull(from);
        to = TrimOrNull(to);

        if (limit is < 1 or > 50 ||
            (q is not null && q.Length is < 2 or > 120) ||
            (category is not null && category.Length is < 2 or > 60) ||
            (brand is not null && brand.Length > 60) ||
            (color is not null && color.Length > 40) ||
            (location is not null && location.Length is < 2 or > 140))
            return false;

        ReportType? kind = null;
        if (reportType is not null)
        {
            if (string.Equals(reportType, "Lost", StringComparison.OrdinalIgnoreCase))
                kind = ReportType.Lost;
            else if (string.Equals(reportType, "Found", StringComparison.OrdinalIgnoreCase))
                kind = ReportType.Found;
            else
                return false;
        }

        static bool TryDate(string? raw, out DateTime? parsed)
        {
            parsed = null;
            if (raw is null) return true;
            if (!DateOnly.TryParseExact(raw, "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ||
                day.Year is < 2000 or > 2100)
                return false;
            parsed = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            return true;
        }

        if (!TryDate(from, out var fromUtc) ||
            !TryDate(to, out var untilUtcInclusive))
            return false;

        if (fromUtc is not null && untilUtcInclusive is not null &&
            fromUtc.Value > untilUtcInclusive.Value)
            return false;

        // "to" is inclusive as a calendar date, but SQL comparisons are
        // exclusive at the following UTC midnight (avoids precision loss).
        DateTime? untilExclusiveUtc = untilUtcInclusive?.AddDays(1);

        if (q is null && category is null && brand is null &&
            color is null && location is null && kind is null &&
            fromUtc is null && untilExclusiveUtc is null)
            return false;

        filters = new ReportSearchFilters(q, category, brand, color,
            location, kind, fromUtc, untilExclusiveUtc, limit);
        error = "";
        return true;
    }

    public IQueryable<ItemReport> Apply(IQueryable<ItemReport> reports, Guid viewerId)
    {
        // Always apply permission and visibility filters BEFORE user search.
        reports = reports.Where(r =>
            r.OwnerId != viewerId && r.Status == ReportStatus.Active && !r.IsHidden);

        if (Query is not null)
        {
            var term = Query.ToLowerInvariant();
            reports = reports.Where(r =>
                r.Title.ToLower().Contains(term) ||
                r.Category.ToLower().Contains(term) ||
                r.LocationText.ToLower().Contains(term) ||
                (r.Brand != null && r.Brand.ToLower().Contains(term)));
        }

        if (Category is not null)
        {
            var category = Category.ToLowerInvariant();
            reports = reports.Where(r => r.Category.ToLower().Contains(category));
        }
        if (Brand is not null)
        {
            var brand = Brand.ToLowerInvariant();
            reports = reports.Where(r =>
                r.Brand != null && r.Brand.ToLower().Contains(brand));
        }
        if (Color is not null)
        {
            var color = Color.ToLowerInvariant();
            reports = reports.Where(r =>
                r.Color != null && r.Color.ToLower().Contains(color));
        }
        if (Location is not null)
        {
            var location = Location.ToLowerInvariant();
            reports = reports.Where(r => r.LocationText.ToLower().Contains(location));
        }
        if (Kind is ReportType kind)
            reports = reports.Where(r => r.ReportType == kind);
        if (FromUtc is DateTime from)
            reports = reports.Where(r => r.OccurredAtUtc >= from);
        if (UntilExclusiveUtc is DateTime until)
            reports = reports.Where(r => r.OccurredAtUtc < until);

        return reports.OrderByDescending(r => r.CreatedAtUtc)
            .ThenBy(r => r.Id).Take(Limit);
    }
}
