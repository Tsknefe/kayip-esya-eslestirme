using System.Globalization;
using System.Security.Claims;
using KayipEsya.Api.Contracts;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Endpoints;

public static class SearchEndpoints
{
    public static IEndpointRouteBuilder MapSearchEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/search/reports", SearchAsync)
            .RequireAuthorization().WithTags("Search");
        return app;
    }

    // Keep the database-side Replace/Lower chain equivalent on SQLite and PostgreSQL.
    // Normalize only search comparisons; never rewrite stored display values.
    private static string NormalizeFilter(string value) =>
        value.Replace("İ", "i").Replace("ı", "i").Replace("Ç", "c").Replace("ç", "c").Replace("Ğ", "g").Replace("ğ", "g").Replace("Ö", "o").Replace("ö", "o").Replace("Ş", "s").Replace("ş", "s").Replace("Ü", "u").Replace("ü", "u").ToLowerInvariant();

    // Campus dates are civil dates at UTC+03:00, independent of server locale.
    private static bool TryCampusDay(string? value, out DateTime? start)
    {
        start = null;
        if (string.IsNullOrEmpty(value)) return true;
        if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date) || date.Year < 1900 || date.Year > 9998)
            return false;
        start = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(3)).UtcDateTime;
        return true;
    }

    private static async Task<IResult> SearchAsync(
        string? q, ClaimsPrincipal principal, AppDbContext db,
        ElasticsearchReportIndex search, CancellationToken ct, int limit = 20,
        string? reportType = null, string? category = null, string? brand = null,
        string? color = null, string? location = null,
        string? dateFrom = null, string? dateTo = null, int? page = null)
    {
        if (!CurrentUser.TryGetId(principal, out var currentUser))
            return Results.Unauthorized();
        q = (q ?? "").Trim();
        reportType = reportType?.Trim();
        category = category?.Trim();
        brand = brand?.Trim();
        color = color?.Trim();
        location = location?.Trim();
        if (!TryCampusDay(dateFrom, out var fromUtc) ||
            !TryCampusDay(dateTo, out var toUtc) ||
            (fromUtc.HasValue && toUtc.HasValue && fromUtc.Value > toUtc.Value))
            return Results.BadRequest(new { message = "Invalid event date range (yyyy-MM-dd, UTC+03:00)." });
        if (page is < 1 or > 1000)
            return Results.BadRequest(new { message = "page must be between 1 and 1000." });

        var filters = new[] { category, brand, color, location };
        var hasFilters = !string.IsNullOrEmpty(reportType) ||
            filters.Any(value => !string.IsNullOrEmpty(value)) || fromUtc.HasValue || toUtc.HasValue;
        if (q.Length == 1 || q.Length > 120 || (!hasFilters && q.Length < 2) ||
            limit < 1 || limit > 50 || filters.Any(value => value is { Length: > 80 }))
            return Results.BadRequest(new { message = "Invalid search query, filter length or limit." });

        ReportType? requestedType = null;
        if (!string.IsNullOrEmpty(reportType))
        {
            if (string.Equals(reportType, "Lost", StringComparison.OrdinalIgnoreCase))
                requestedType = ReportType.Lost;
            else if (string.Equals(reportType, "Found", StringComparison.OrdinalIgnoreCase))
                requestedType = ReportType.Found;
            else
                return Results.BadRequest(new { message = "Invalid report type." });
        }

        // Filter before limiting results. Elasticsearch's unfiltered top-N candidates
        // cannot guarantee complete filtered results. Keep the legacy text-only path
        // for callers that have not opted into pagination.
        if (hasFilters || page.HasValue)
        {
            var query = db.Reports.AsNoTracking().Where(r =>
                r.Status == ReportStatus.Active && !r.IsHidden && r.OwnerId != currentUser);
            if (requestedType is ReportType type)
                query = query.Where(r => r.ReportType == type);
            if (fromUtc is DateTime start)
                query = query.Where(r => r.OccurredAtUtc >= start);
            if (toUtc is DateTime end)
            {
                var exclusiveEnd = end.AddDays(1);
                query = query.Where(r => r.OccurredAtUtc < exclusiveEnd);
            }
            if (q.Length > 0)
            {
                var term = NormalizeFilter(q);
                query = query.Where(r => r.Title.Replace("İ", "i").Replace("ı", "i").Replace("Ç", "c").Replace("ç", "c").Replace("Ğ", "g").Replace("ğ", "g").Replace("Ö", "o").Replace("ö", "o").Replace("Ş", "s").Replace("ş", "s").Replace("Ü", "u").Replace("ü", "u").Replace("I", "i").ToLower().Contains(term) ||
                    r.LocationText.Replace("İ", "i").Replace("ı", "i").Replace("Ç", "c").Replace("ç", "c").Replace("Ğ", "g").Replace("ğ", "g").Replace("Ö", "o").Replace("ö", "o").Replace("Ş", "s").Replace("ş", "s").Replace("Ü", "u").Replace("ü", "u").Replace("I", "i").ToLower().Contains(term));
            }
            if (!string.IsNullOrEmpty(category))
            {
                var term = NormalizeFilter(category);
                query = query.Where(r => r.Category.Replace("İ", "i").Replace("ı", "i").Replace("Ç", "c").Replace("ç", "c").Replace("Ğ", "g").Replace("ğ", "g").Replace("Ö", "o").Replace("ö", "o").Replace("Ş", "s").Replace("ş", "s").Replace("Ü", "u").Replace("ü", "u").Replace("I", "i").ToLower().Contains(term));
            }
            if (!string.IsNullOrEmpty(brand))
            {
                var term = NormalizeFilter(brand);
                query = query.Where(r => r.Brand != null && r.Brand.Replace("İ", "i").Replace("ı", "i").Replace("Ç", "c").Replace("ç", "c").Replace("Ğ", "g").Replace("ğ", "g").Replace("Ö", "o").Replace("ö", "o").Replace("Ş", "s").Replace("ş", "s").Replace("Ü", "u").Replace("ü", "u").Replace("I", "i").ToLower().Contains(term));
            }
            if (!string.IsNullOrEmpty(color))
            {
                var term = NormalizeFilter(color);
                query = query.Where(r => r.Color != null && r.Color.Replace("İ", "i").Replace("ı", "i").Replace("Ç", "c").Replace("ç", "c").Replace("Ğ", "g").Replace("ğ", "g").Replace("Ö", "o").Replace("ö", "o").Replace("Ş", "s").Replace("ş", "s").Replace("Ü", "u").Replace("ü", "u").Replace("I", "i").ToLower().Contains(term));
            }
            if (!string.IsNullOrEmpty(location))
            {
                var term = NormalizeFilter(location);
                query = query.Where(r => r.LocationText.Replace("İ", "i").Replace("ı", "i").Replace("Ç", "c").Replace("ç", "c").Replace("Ğ", "g").Replace("ğ", "g").Replace("Ö", "o").Replace("ö", "o").Replace("Ş", "s").Replace("ş", "s").Replace("Ü", "u").Replace("ü", "u").Replace("I", "i").ToLower().Contains(term));
            }
            var ordered = query.OrderByDescending(r => r.CreatedAtUtc).ThenBy(r => r.Id);
            if (page is int requestedPage)
            {
                var rows = await ordered.Skip((requestedPage - 1) * limit)
                    .Take(limit + 1).ToListAsync(ct);
                var hasNext = rows.Count > limit && requestedPage < 1000;
                return Results.Ok(new
                {
                    items = rows.Take(limit).Select(MatchPreview.From),
                    page = requestedPage,
                    pageSize = limit,
                    hasNext
                });
            }
            var filtered = await ordered.Take(limit).ToListAsync(ct);
            return Results.Ok(filtered.Select(MatchPreview.From));
        }

        // Elasticsearch is only a candidate generator. DB is always the authority.
        IReadOnlyList<Guid>? ids = null;
        try
        {
            ids = await search.SearchIdsAsync(q, limit, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            // Elasticsearch may be unavailable: safe, bounded DB fallback.
        }

        List<ItemReport> results;
        if (ids is not null)
        {
            if (ids.Count == 0) return Results.Ok(Array.Empty<MatchPreview>());
            var candidates = await db.Reports.AsNoTracking()
                .Where(r => ids.Contains(r.Id) && r.Status == ReportStatus.Active && !r.IsHidden &&
                    r.OwnerId != currentUser)
                .ToListAsync(ct);
            var byId = candidates.ToDictionary(r => r.Id);
            results = ids.Distinct().Where(byId.ContainsKey)
                .Select(id => byId[id]).Take(limit).ToList();
        }
        else
        {
            results = await db.Reports.AsNoTracking()
                .Where(r => r.Status == ReportStatus.Active && !r.IsHidden &&
                    r.OwnerId != currentUser &&
                    (r.Title.Contains(q) || r.LocationText.Contains(q)))
                .OrderByDescending(r => r.CreatedAtUtc).Take(limit).ToListAsync(ct);
        }
        return Results.Ok(results.Select(MatchPreview.From));
    }
}
