using System.Security.Claims;
using System.Globalization;
using KayipEsya.Api.Contracts;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Endpoints;

public static class ReportEndpoints
{
    public static IEndpointRouteBuilder MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        var reports = app.MapGroup("/api/v1/reports").WithTags("Reports")
            .RequireAuthorization();
        reports.MapPost("/", CreateAsync);
        reports.MapGet("/mine", MineAsync);
        reports.MapGet("/map-pins", MapPinsAsync);
        reports.MapPatch("/{id:guid}/map-location", UpdateMapLocationAsync);
        reports.MapPost("/category-suggestion", SuggestCategoryAsync).RequireRateLimiting("category-suggestion");
        reports.MapGet("/{id:guid}", GetAsync);
        reports.MapPatch("/{id:guid}/status", ChangeStatusAsync);
        reports.MapPatch("/{id:guid}/identity", UpdateIdentityAsync);
        reports.MapGet("/{id:guid}/matches", MatchesAsync).WithTags("Matches");
        reports.MapGet("/{id:guid}/hybrid-matches", HybridMatchesAsync).WithTags("Matches");
        reports.MapGet("/{id:guid}/hybrid-match-explanation", HybridMatchExplanationAsync).WithTags("Matches");
        return app;
    }

    private static async Task<IResult> CreateAsync(
        CreateReportRequest req, ClaimsPrincipal principal, AppDbContext db,
        RabbitMqReportPublisher events, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId)) return Results.Unauthorized();
        string category = (req.Category ?? "").Trim();
        string title = (req.Title ?? "").Trim();
        string description = (req.Description ?? "").Trim();
        string location = (req.LocationText ?? "").Trim();
        string? color = req.Color?.Trim();
        string? brand = req.Brand?.Trim();
        if (!Enum.IsDefined(req.ReportType) || category.Length is < 2 or > 60 ||
            title.Length is < 3 or > 120 || description.Length > 2000 ||
            location.Length is < 3 or > 140 || color?.Length > 40 || brand?.Length > 60 ||
            req.OccurredAt == default || req.OccurredAt > DateTimeOffset.UtcNow.AddDays(1))
            return Results.BadRequest(new { message = "Gecersiz esya kaydi. Alanlari kontrol edin." });

        if (!ReportMapCoordinateRules.TryNormalize(req.Latitude, req.Longitude,
            out var latitude, out var longitude))
            return Results.BadRequest(new { message = "Harita koordinatlari gecersiz." });

        // Defense in depth: never trust a browser-only preflight.
        var safety = SensitiveContentGuard.Analyze(title, description, location);
        if (safety.RequiresReview)
            return Results.BadRequest(new {
                message = "Ilan metninde hassas bilgi olasiligi var. Alanlari duzeltin.",
                warnings = safety.Warnings
            });

        var report = new ItemReport
        {
            OwnerId = userId, ReportType = req.ReportType, Category = category,
            Title = title, Description = description, Color = color, Brand = brand,
            LocationText = location, OccurredAtUtc = req.OccurredAt.UtcDateTime,
            Latitude = latitude, Longitude = longitude
        };
        db.Reports.Add(report);
        await db.SaveChangesAsync(ct);
        ApiTelemetry.ReportsCreated.Add(1);
        await events.PublishChangedAsync(report.Id, ct);
        return Results.Created($"/api/v1/reports/{report.Id}", ReportResponse.From(report));
    }

    // Authenticated, bounded public map overview. Never send owner/contact or hidden reports.
    private static async Task<IResult> MapPinsAsync(
        ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out _)) return Results.Unauthorized();
        var visible = await db.Reports.AsNoTracking()
            .Where(r => r.Status == ReportStatus.Active && !r.IsHidden &&
                        r.Latitude != null && r.Longitude != null)
            .OrderByDescending(r => r.CreatedAtUtc).ThenBy(r => r.Id)
            .Take(200).ToListAsync(ct);
        return Results.Ok(visible.Select(ReportMapPin.From));
    }

    // Owner-only update or removal. Coordinates are approximate, opt-in, and nullable.
    private static async Task<IResult> UpdateMapLocationAsync(
        Guid id, UpdateReportMapLocationRequest req,
        ClaimsPrincipal principal, AppDbContext db,
        RabbitMqReportPublisher events, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid ownerId))
            return Results.Unauthorized();
        var exists = await db.Reports.AsNoTracking()
            .AnyAsync(r => r.Id == id && r.OwnerId == ownerId, ct);
        if (!exists) return Results.NotFound();
        if (!ReportMapCoordinateRules.TryNormalize(req.Latitude, req.Longitude,
            out var latitude, out var longitude))
            return Results.BadRequest(new { message = "Harita koordinatlari gecersiz." });

        int changed = await db.Reports
            .Where(r => r.Id == id && r.OwnerId == ownerId &&
                r.Status == ReportStatus.Active && !r.IsHidden)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(r => r.Latitude, latitude)
                .SetProperty(r => r.Longitude, longitude), ct);
        if (changed != 1) return Results.Conflict(new
        { message = "Yalnizca aktif ve gorunur ilanlarin konumu degistirilebilir." });
        var updated = await db.Reports.AsNoTracking()
            .FirstAsync(r => r.Id == id && r.OwnerId == ownerId, ct);
        await events.PublishChangedAsync(id, ct);
        return Results.Ok(ReportResponse.From(updated));
    }

    // Read-only advisory suggestion. Does not persist or mutate report fields.
    private sealed record CategorySuggestionRequest(string? Title);

    private static IResult SuggestCategoryAsync(
        CategorySuggestionRequest req, ClaimsPrincipal principal)
    {
        if (!CurrentUser.TryGetId(principal, out _)) return Results.Unauthorized();
        string title = (req.Title ?? "").Trim();
        if (title.Length is < 3 or > 120)
            return Results.BadRequest(new { message = "Baslik 3-120 karakter olmali." });
        var safety = SensitiveContentGuard.Analyze(title, null, null);
        if (safety.RequiresReview)
            return Results.BadRequest(new
            {
                message = "Baslikta hassas bilgi olasiligi var; once duzeltin.",
                warnings = safety.Warnings
            });
        return Results.Ok(CategoryCompatibility.SuggestFromTitle(title));
    }

    private static async Task<IResult> MineAsync(
        ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId)) return Results.Unauthorized();
        var reports = await db.Reports.AsNoTracking().Where(r => r.OwnerId == userId)
            .OrderByDescending(r => r.CreatedAtUtc).Take(100).ToListAsync(ct);
        return Results.Ok(reports.Select(ReportResponse.From));
    }

    private static async Task<IResult> GetAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId)) return Results.Unauthorized();
        var report = await db.Reports.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == id && r.OwnerId == userId, ct);
        return report is null ? Results.NotFound() : Results.Ok(ReportResponse.From(report));
    }

    // Owner-controlled correction of user-entered title and brand only.
    // The vision model never writes these fields. Optimistic comparison prevents
    // overwriting a newer edit from another tab. Existing claims are protected.
    private static async Task<IResult> UpdateIdentityAsync(
        Guid id, UpdateReportIdentityRequest request, ClaimsPrincipal principal,
        AppDbContext db, RabbitMqReportPublisher events, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid ownerId))
            return Results.Unauthorized();

        var report = await db.Reports.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == id && r.OwnerId == ownerId, ct);
        if (report is null) return Results.NotFound();
        if (report.Status != ReportStatus.Active || report.IsHidden)
            return Results.Conflict(new
            { message = "Yalnizca aktif ve gorunur ilanlar duzenlenebilir." });

        string title = (request.Title ?? "").Trim();
        string? brand = string.IsNullOrWhiteSpace(request.Brand)
            ? null : request.Brand.Trim();
        if (title.Length is < 3 or > 120 || brand?.Length > 60 ||
            request.ExpectedTitle is null ||
            request.ExpectedTitle.Length > 120 ||
            request.ExpectedBrand?.Length > 60)
            return Results.BadRequest(new { message = "Baslik veya marka alani gecersiz." });

        var textSafety = SensitiveContentGuard.Analyze(title, brand, null);
        if (textSafety.RequiresReview)
            return Results.BadRequest(new
            { message = "Baslik veya marka alaninda hassas bilgi olasiligi var.",
              warnings = textSafety.Warnings });

        var titleBrand = ReportBrandConsistency.Inspect(title, brand);
        if (titleBrand.RequiresCorrection)
            return Results.BadRequest(new
            { message = "Baslik ve marka alani tutarsiz. Ikisini birlikte duzeltin.",
              brandConsistency = titleBrand });

        // Serialize with claim creation and report closure before reading claims.
        // Keep validation above the transaction to minimize lock duration.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        int locked = await db.Reports.Where(r => r.Id == id && r.OwnerId == ownerId &&
                r.Status == ReportStatus.Active && !r.IsHidden)
            .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.Status, r => r.Status), ct);
        if (locked != 1)
            return Results.Conflict(new
            { message = "Ilan baska bir oturumda degisti. Sayfayi yenileyip tekrar dene." });

        bool claimInProgress = await db.OwnershipClaims.AsNoTracking().AnyAsync(
            claim => (claim.LostReportId == id || claim.FoundReportId == id) &&
                (claim.Status == OwnershipClaimStatus.Pending ||
                 claim.Status == OwnershipClaimStatus.Approved), ct);
        if (claimInProgress)
            return Results.Conflict(new
            { message = "Bekleyen veya onayli sahiplik basvurusu olan ilan duzenlenemez." });

        // Atomically compare original values. No partial title-only update.
        int changed = await db.Reports
            .Where(r => r.Id == id && r.OwnerId == ownerId &&
                r.Status == ReportStatus.Active && !r.IsHidden &&
                r.Title == request.ExpectedTitle && r.Brand == request.ExpectedBrand)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(r => r.Title, title)
                .SetProperty(r => r.Brand, brand), ct);
        if (changed != 1)
            return Results.Conflict(new
            { message = "Ilan baska bir oturumda degisti. Sayfayi yenileyip tekrar dene." });

        // Refresh response without exposing other users' report internals.
        var updated = await db.Reports.AsNoTracking()
            .FirstAsync(r => r.Id == id && r.OwnerId == ownerId, ct);
        await tx.CommitAsync(ct);
        await events.PublishChangedAsync(id, ct);
        return Results.Ok(new
        {
            report = ReportResponse.From(updated),
            brandConsistency = ReportBrandConsistency.Inspect(updated.Title, updated.Brand),
            note = "Ilani yalnizca sahibi duzeltti. Fotoğraftaki marka yapay zeka tarafindan dogrulanmis sayilmaz."
        });
    }

    private static async Task<IResult> ChangeStatusAsync(
        Guid id, UpdateReportStatusRequest request, ClaimsPrincipal principal,
        AppDbContext db, RabbitMqReportPublisher events, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId)) return Results.Unauthorized();
        if (!Enum.IsDefined(request.Status)) return Results.BadRequest();
        // Claim creation takes the same report write lock before checking eligibility.
        // Read the status and claims only after acquiring it, not from a stale snapshot.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        int locked = await db.Reports.Where(r => r.Id == id && r.OwnerId == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.Status, r => r.Status), ct);
        if (locked != 1) return Results.NotFound();

        var report = await db.Reports.AsNoTracking()
            .FirstAsync(r => r.Id == id && r.OwnerId == userId, ct);
        if (report.IsHidden)
            return Results.Conflict(new { message = "Gizlenen ilanlarin durumu degistirilemez." });
        // Idempotent retry; no event or durable update.
        if (report.Status == request.Status)
            return Results.Ok(ReportResponse.From(report));
        if (report.Status != ReportStatus.Active)
            return Results.Conflict(new { message = "Kapatilan ilan yeniden acilamaz veya durumu degistirilemez." });

        if (await db.OwnershipClaims.AnyAsync(c =>
            (c.LostReportId == id || c.FoundReportId == id) &&
            (c.Status == OwnershipClaimStatus.Pending || c.Status == OwnershipClaimStatus.Approved ||
             c.Status == OwnershipClaimStatus.Delivered), ct))
            return Results.Conflict(new { message = "Sahiplik sureci devam eden veya teslim kaydi bulunan ilan kapatilamaz." });

        int changed = await db.Reports
            .Where(r => r.Id == id && r.OwnerId == userId &&
                r.Status == ReportStatus.Active && !r.IsHidden)
            .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.Status, request.Status), ct);
        if (changed != 1)
            return Results.Conflict(new { message = "Ilan durumu degismis." });

        report.Status = request.Status;
        await tx.CommitAsync(ct);
        await events.PublishChangedAsync(report.Id, ct);
        return Results.Ok(ReportResponse.From(report));
    }

    /// <summary>
    /// Explainable text + photo matching, independent from Redis so photo
    /// uploads/deletions are never hidden behind a stale cached result.
    /// Candidate images remain private; only score components are exposed.
    /// </summary>
    private static async Task<IResult> HybridMatchesAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db, PhotoStorage storage,
        CancellationToken ct, double minScore = 0.45, int limit = 10)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();
        if (!double.IsFinite(minScore) || minScore is < 0.45 or > 1 ||
            limit is < 1 or > 20)
            return Results.BadRequest(new
            { message = "minScore 0.45-1, limit 1-20 olmali." });

        var source = await db.Reports.AsNoTracking().FirstOrDefaultAsync(
            r => r.Id == id && r.OwnerId == userId, ct);
        if (source is null) return Results.NotFound();
        if (source.Status != ReportStatus.Active || source.IsHidden)
            return Results.Ok(Array.Empty<HybridMatchResponse>());

        var sourceImage = PhotoSimilarity.TryFingerprint(storage.FullPath(source.Id));
        if (sourceImage is not null && !PhotoSimilarity.HasUsableTexture(sourceImage))
            sourceImage = null;

        var opposite = source.ReportType == ReportType.Lost
            ? ReportType.Found : ReportType.Lost;
        // Pilot-scale bounded scan; later store image fingerprints in a search index.
        var candidates = await db.Reports.AsNoTracking()
            .Where(r => r.ReportType == opposite &&
                r.Status == ReportStatus.Active && !r.IsHidden && r.OwnerId != userId)
            .OrderByDescending(r => r.CreatedAtUtc)
            .ThenBy(r => r.Id)
            .Take(200).ToListAsync(ct);

        var results = new List<HybridMatchResponse>();
        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            if (!CategoryCompatibility.AreCompatible(source, candidate))
                continue;

            double textScore = MatchingService.Similarity(source, candidate);
            double? imageScore = null;
            if (sourceImage is not null)
            {
                var candidateImage = PhotoSimilarity.TryFingerprint(
                    storage.FullPath(candidate.Id));
                if (candidateImage is not null &&
                    PhotoSimilarity.HasUsableTexture(candidateImage))
                    imageScore = PhotoSimilarity.Score(sourceImage, candidateImage);
            }
            var score = HybridMatchingService.Combine(textScore, imageScore);
            if (score.Score >= minScore)
                results.Add(new HybridMatchResponse(score.Score, score.TextScore,
                    score.ImageScore, score.PhotoUsed, MatchPreview.From(candidate),
                    PhotoEvidenceReview.Classify(score.TextScore, score.ImageScore)));
        }
        return Results.Ok(results
            .OrderByDescending(x => x.Score).ThenBy(x => x.Candidate.Id)
            .Take(limit).ToArray());
    }

    /// <summary>
    /// Explains why an owner's hybrid match list may be empty. Only aggregate
    /// reason codes are returned: no candidates, category mismatch, or score
    /// below the threshold. No individual hidden/below-threshold reports leak.
    /// Uses the same score calculation and 200-item scan bound as hybrid-matches.
    /// </summary>
    private static async Task<IResult> HybridMatchExplanationAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        PhotoStorage storage, CancellationToken ct, double minScore = 0.45)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();
        if (!double.IsFinite(minScore) || minScore is < 0.45 or > 1)
            return Results.BadRequest(new { message = "minScore 0.45-1 olmali." });

        var source = await db.Reports.AsNoTracking().FirstOrDefaultAsync(
            r => r.Id == id && r.OwnerId == userId, ct);
        if (source is null) return Results.NotFound();
        if (source.Status != ReportStatus.Active || source.IsHidden)
            return Results.Ok(MatchExplanation.Build(
                false, 0, 0, 0, false, false, minScore));

        var opposite = source.ReportType == ReportType.Lost
            ? ReportType.Found : ReportType.Lost;

        // 201st entry is a sentinel: never mistake a 200-row scan for
        // an exhaustive search across all older candidate reports.
        var visible = await db.Reports.AsNoTracking()
            .Where(r => r.ReportType == opposite &&
                r.Status == ReportStatus.Active && !r.IsHidden &&
                r.OwnerId != userId)
            .OrderByDescending(r => r.CreatedAtUtc)
            .ThenBy(r => r.Id)
            .Take(201).ToListAsync(ct);
        bool partial = visible.Count > 200;
        var sample = visible.Take(200);

        var inCategory = sample
            .Where(r => CategoryCompatibility.AreCompatible(source, r))
            .ToList();

        if (inCategory.Count == 0)
            return Results.Ok(MatchExplanation.Build(
                true, Math.Min(visible.Count, 200), 0, 0, partial, false, minScore));

        var sourcePhoto = PhotoSimilarity.TryFingerprint(storage.FullPath(source.Id));
        if (sourcePhoto is not null && !PhotoSimilarity.HasUsableTexture(sourcePhoto))
            sourcePhoto = null;

        int passing = 0;
        bool photoCompared = false;
        foreach (var candidate in inCategory)
        {
            ct.ThrowIfCancellationRequested();
            double text = MatchingService.Similarity(source, candidate);
            double? imageScore = null;
            if (sourcePhoto is not null)
            {
                var candidatePhoto = PhotoSimilarity.TryFingerprint(storage.FullPath(candidate.Id));
                if (candidatePhoto is not null &&
                    PhotoSimilarity.HasUsableTexture(candidatePhoto))
                {
                    imageScore = PhotoSimilarity.Score(sourcePhoto, candidatePhoto);
                    photoCompared = true;
                }
            }
            if (HybridMatchingService.Combine(text, imageScore).Score >= minScore)
                passing++;
        }

        return Results.Ok(MatchExplanation.Build(
            true, Math.Min(visible.Count, 200), inCategory.Count,
            passing, partial, photoCompared, minScore));
    }

    private static async Task<IResult> MatchesAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db, MatchCache cache,
        CancellationToken ct, double minScore = 0.45, int limit = 10)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId)) return Results.Unauthorized();
        if (minScore is < 0.45 or > 1 || limit is < 1 or > 50)
            return Results.BadRequest(new { message = "minScore 0.45-1, limit 1-50 olmali." });
        var source = await db.Reports.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == id && r.OwnerId == userId, ct);
        if (source is null) return Results.NotFound();
        if (source.Status != ReportStatus.Active || source.IsHidden) return Results.Ok(Array.Empty<MatchResponse>());

        // Scoped by both authenticated owner and source report. TTL limits stale matches.
        // The source ownership/status check above is always performed against the DB.
        string key = $"matches:v2:{userId:N}:{id:N}:{minScore.ToString("R", CultureInfo.InvariantCulture)}:{limit}";
        var cached = await cache.TryGetAsync<List<MatchResponse>>(key, ct);
        if (cached is not null)
        {
            // A report can be hidden or resolved after the cache entry was made.
            // The authoritative database is checked before returning any preview.
            var candidateIds = cached.Select(c => c.Candidate.Id).Distinct().ToArray();
            var visibleIds = await db.Reports.AsNoTracking()
                .Where(r => candidateIds.Contains(r.Id) &&
                    r.Status == ReportStatus.Active && !r.IsHidden && r.OwnerId != userId)
                .Select(r => r.Id).ToListAsync(ct);
            var allowed = visibleIds.ToHashSet();
            return Results.Ok(cached.Where(c => allowed.Contains(c.Candidate.Id)).ToArray());
        }

        var opposite = source.ReportType == ReportType.Lost ? ReportType.Found : ReportType.Lost;
        var candidates = await db.Reports.AsNoTracking()
            .Where(r => r.ReportType == opposite && r.Status == ReportStatus.Active &&
                r.OwnerId != userId && !r.IsHidden)
            .OrderByDescending(r => r.CreatedAtUtc).Take(500).ToListAsync(ct);
        var matches = candidates
            .Where(c => CategoryCompatibility.AreCompatible(source, c))
            .Select(c => new MatchResponse(MatchingService.Similarity(source, c), MatchPreview.From(c)))
            .Where(m => m.Score >= minScore)
            .OrderByDescending(m => m.Score).Take(limit).ToList();
        await cache.TrySetAsync(key, matches, ct);
        return Results.Ok(matches);
    }
}
