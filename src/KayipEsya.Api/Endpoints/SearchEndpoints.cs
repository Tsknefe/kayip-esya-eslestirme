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
            .RequireAuthorization().RequireRateLimiting("report-search")
            .WithTags("Search");
        return app;
    }

    private static async Task<IResult> SearchAsync(
        ClaimsPrincipal principal, AppDbContext db,
        ElasticsearchReportIndex search, CancellationToken ct,
        string? q = null, int limit = 20,
        string? category = null, string? brand = null, string? color = null,
        string? location = null, string? reportType = null,
        string? from = null, string? to = null)
    {
        if (!CurrentUser.TryGetId(principal, out var currentUser))
            return Results.Unauthorized();
        if (!ReportSearchFilters.TryCreate(q, category, brand, color,
            location, reportType, from, to, limit, out var filters, out var error))
            return Results.BadRequest(new { message = error });

        // Structured filters must run in the database BEFORE taking a page.
        // Filtering a bounded Elasticsearch candidate list AFTER retrieval
        // would silently miss valid results. Keep ES only for legacy text-only
        // lookups; in both paths the database checks current visibility.
        if (filters.HasStructuredFilters)
        {
            var filtered = await filters.Apply(db.Reports.AsNoTracking(), currentUser)
                .ToListAsync(ct);
            return Results.Ok(filtered.Select(MatchPreview.From));
        }
        q = filters.Query!;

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
