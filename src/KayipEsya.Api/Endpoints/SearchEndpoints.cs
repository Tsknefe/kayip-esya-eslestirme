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

    private static async Task<IResult> SearchAsync(
        string q, ClaimsPrincipal principal, AppDbContext db,
        ElasticsearchReportIndex search, CancellationToken ct, int limit = 20)
    {
        if (!CurrentUser.TryGetId(principal, out var currentUser))
            return Results.Unauthorized();
        q = (q ?? "").Trim();
        if (q.Length < 2 || q.Length > 120 || limit < 1 || limit > 50)
            return Results.BadRequest(new { message = "q 2-120 karakter, limit 1-50 olmali." });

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
