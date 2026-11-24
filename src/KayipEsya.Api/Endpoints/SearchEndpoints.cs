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

    private static async Task<IResult> SearchAsync(
        string? q, ClaimsPrincipal principal, AppDbContext db,
        ElasticsearchReportIndex search, CancellationToken ct, int limit = 20,
        string? reportType = null, string? category = null, string? brand = null,
        string? color = null, string? location = null)
    {
        if (!CurrentUser.TryGetId(principal, out var currentUser))
            return Results.Unauthorized();
        q = (q ?? "").Trim();
        reportType = reportType?.Trim();
        category = category?.Trim();
        brand = brand?.Trim();
        color = color?.Trim();
        location = location?.Trim();
        var filters = new[] { category, brand, color, location };
        var hasFilters = !string.IsNullOrEmpty(reportType) ||
            filters.Any(value => !string.IsNullOrEmpty(value));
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
        // cannot guarantee complete filtered results. Keep the legacy text-only path.
        if (hasFilters)
        {
            var query = db.Reports.AsNoTracking().Where(r =>
                r.Status == ReportStatus.Active && !r.IsHidden && r.OwnerId != currentUser);
            if (requestedType is ReportType type)
                query = query.Where(r => r.ReportType == type);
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
            var filtered = await query.OrderByDescending(r => r.CreatedAtUtc)
                .ThenBy(r => r.Id).Take(limit).ToListAsync(ct);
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
