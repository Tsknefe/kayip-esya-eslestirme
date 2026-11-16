using System.Security.Claims;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Endpoints;

/// <summary>
/// Authorized owner-only photo API. Image capture itself is the web/mobile
/// client's responsibility; API receives a multipart field named "file".
/// </summary>
public static class PhotoEndpoints
{
    public static IEndpointRouteBuilder MapPhotoEndpoints(this IEndpointRouteBuilder app)
    {
        var photos = app.MapGroup("/api/v1/reports/{id:guid}/photo")
            .RequireAuthorization().WithTags("Photos");
        // Upload can optionally invoke the same local AI inference; rate-limit uploads too.
        photos.MapPost("/", UploadAsync).RequireRateLimiting("local-ai");
        photos.MapGet("/", GetAsync);
        photos.MapGet("/thumbnail", ThumbnailAsync);
        photos.MapGet("/analyze", AnalyzeAsync);
        photos.MapPost("/recognize", RecognizeAsync).RequireRateLimiting("local-ai");
        photos.MapPost("/privacy-check", PrivacyCheckAsync).RequireRateLimiting("local-ai");
        photos.MapGet("/similar", SimilarAsync);
        photos.MapDelete("/", DeleteAsync);
        return app;
    }

    private static async Task<bool> IsOwnerAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db, CancellationToken ct)
    {
        return CurrentUser.TryGetId(principal, out Guid userId) &&
            await db.Reports.AsNoTracking()
                .AnyAsync(r => r.Id == id && r.OwnerId == userId, ct);
    }

    // When autoRecognize=true, include model suggestions in the upload response.
    // The saved report is NEVER updated by the model.
    private static async Task<IResult> UploadAsync(
        Guid id, HttpRequest request, ClaimsPrincipal principal,
        AppDbContext db, PhotoStorage storage, LocalAiService ai,
        CancellationToken ct, bool autoRecognize = false)
    {
        if (!CurrentUser.TryGetId(principal, out Guid ownerId))
            return Results.Unauthorized();

        var report = await db.Reports.AsNoTracking().FirstOrDefaultAsync(
            r => r.Id == id && r.OwnerId == ownerId, ct);
        if (report is null)
            return Results.NotFound();

        if (request.ContentLength is null)
            return Results.StatusCode(StatusCodes.Status411LengthRequired);
        if (request.ContentLength > PhotoStorage.MaxRequestBytes)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        if (!request.HasFormContentType)
            return Results.BadRequest(new { message = "multipart/form-data bekleniyor." });

        IFormCollection form;
        try { form = await request.ReadFormAsync(ct); }
        catch (InvalidDataException)
        {
            return Results.BadRequest(new { message = "Gecersiz multipart form." });
        }
        var file = form.Files.GetFile("file");
        if (file is null)
            return Results.BadRequest(new { message = "file isimli fotograf alani gerekli." });

        var status = await storage.SaveAsync(id, file, ct);
        if (status != PhotoSaveStatus.Saved)
            return status switch
            {
                PhotoSaveStatus.AlreadyExists => Results.Conflict(new
                    { message = "Bu bildirim icin bir fotograf zaten var. Once silmelisin." }),
                PhotoSaveStatus.TooLarge =>
                    Results.StatusCode(StatusCodes.Status413PayloadTooLarge),
                _ => Results.BadRequest(new
                    { message = "Yalnizca gecerli JPEG, PNG veya WebP fotograf kabul edilir." })
            };

        LocalAiService.VisionSuggestion? aiSuggestion = null;
        string aiStatus = "not_requested";
        if (autoRecognize)
        {
            aiStatus = ai.Enabled ? "unavailable" : "disabled";
            if (ai.Enabled)
            {
                try
                {
                    // Only the private, sanitized JPEG is ever sent to the
                    // explicitly loopback-only Ollama endpoint.
                    byte[] sanitized = await File.ReadAllBytesAsync(storage.FullPath(id), ct);
                    aiSuggestion = await ai.RecognizeAsync(sanitized, ct);
                    aiStatus = "ready";
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception)
                {
                    // Photo upload is successful even when AI is busy/unavailable.
                    // No model internals, private paths or tokens are exposed.
                }
            }
        }

        return Results.Created($"/api/v1/reports/{id}/photo", new
        {
            reportId = id,
            contentType = "image/jpeg",
            photoUrl = $"/api/v1/reports/{id}/photo",
            thumbnailUrl = $"/api/v1/reports/{id}/photo/thumbnail",
            aiStatus,
            aiSuggestion,
            aiConsistency = aiSuggestion is null
                ? null : PhotoReportConsistency.Compare(report, aiSuggestion)
        });
    }

    private static async Task<IResult> GetAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        PhotoStorage storage, CancellationToken ct)
    {
        if (!await IsOwnerAsync(id, principal, db, ct)) return Results.NotFound();
        string path = storage.FullPath(id);
        return File.Exists(path) ? Results.File(path, "image/jpeg") : Results.NotFound();
    }

    private static async Task<IResult> ThumbnailAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        PhotoStorage storage, CancellationToken ct)
    {
        if (!await IsOwnerAsync(id, principal, db, ct)) return Results.NotFound();
        string path = storage.FullPath(id, thumbnail: true);
        return File.Exists(path) ? Results.File(path, "image/jpeg") : Results.NotFound();
    }

    // Uses the locally running learned vision model when enabled.
    // No report state or metadata is changed by suggestions.
    private static async Task<IResult> RecognizeAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        PhotoStorage storage, LocalAiService ai, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();
        var report = await db.Reports.AsNoTracking().FirstOrDefaultAsync(
            r => r.Id == id && r.OwnerId == userId, ct);
        if (report is null)
            return Results.NotFound();
        if (!ai.Enabled)
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Local AI is disabled.");

        string path = storage.FullPath(id);
        if (!File.Exists(path)) return Results.NotFound();
        try
        {
            var bytes = await File.ReadAllBytesAsync(path, ct);
            var suggestion = await ai.RecognizeAsync(bytes, ct);
            // Preserve existing recognition fields for older clients.
            // Add advisory comparison; never persist or change the report.
            return Results.Ok(new
            {
                suggestion.Category,
                suggestion.Color,
                suggestion.Brand,
                suggestion.RequiresReview,
                suggestion.Method,
                suggestion.Note,
                consistency = PhotoReportConsistency.Compare(report, suggestion)
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Do not return model responses, image contents, private file paths
            // or internal connection details to clients.
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Local vision model is unavailable.");
        }
    }

    // Private, owner-only privacy preflight. No model output is stored.
    // A successful response is NOT permission to publish or evidence of safety.
    private static async Task<IResult> PrivacyCheckAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        PhotoStorage storage, LocalAiService ai, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();
        if (!await db.Reports.AsNoTracking().AnyAsync(
                r => r.Id == id && r.OwnerId == userId, ct))
            return Results.NotFound();
        if (!ai.Enabled)
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Local privacy vision check is unavailable.");

        string path = storage.FullPath(id);
        if (!File.Exists(path)) return Results.NotFound();
        try
        {
            var bytes = await File.ReadAllBytesAsync(path, ct);
            var assessment = await ai.ScanPrivacyAsync(bytes, ct);
            return Results.Ok(assessment);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            // Fail closed. Do not leak images, internal paths or model responses.
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Local privacy vision check is unavailable.");
        }
    }

    private static async Task<IResult> AnalyzeAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        PhotoStorage storage, CancellationToken ct)
    {
        if (!await IsOwnerAsync(id, principal, db, ct)) return Results.NotFound();
        string path = storage.FullPath(id);
        if (!File.Exists(path)) return Results.NotFound();
        return Results.Ok(PhotoColorAnalyzer.Analyze(path));
    }

    // Visual similarity is a candidate signal only, never a probability of ownership.
    // No candidate photo bytes or filenames are returned to the requester.
    private sealed record PhotoMatchCandidate(Guid ReportId, double Similarity);

    private static async Task<IResult> SimilarAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        PhotoStorage storage, CancellationToken ct,
        double minSimilarity = 0.75, int limit = 10)
    {
        if (double.IsNaN(minSimilarity) || double.IsInfinity(minSimilarity) ||
            minSimilarity < 0.65 || minSimilarity > 1 || limit < 1 || limit > 20)
            return Results.BadRequest(new
            { message = "minSimilarity 0.65-1, limit 1-20 olmali." });

        if (!CurrentUser.TryGetId(principal, out var userId))
            return Results.Unauthorized();

        var source = await db.Reports.AsNoTracking().FirstOrDefaultAsync(
            r => r.Id == id && r.OwnerId == userId, ct);
        if (source is null) return Results.NotFound();
        if (source.Status != ReportStatus.Active || source.IsHidden)
            return Results.Ok(new { matches = Array.Empty<PhotoMatchCandidate>(),
                note = "Yalnizca aktif bildirimler karsilastirilabilir." });

        var sourcePath = storage.FullPath(id);
        var sourceHash = PhotoSimilarity.TryFingerprint(sourcePath);
        if (sourceHash is null) return Results.NotFound();
        if (!PhotoSimilarity.HasUsableTexture(sourceHash))
            return Results.Ok(new
            {
                matches = Array.Empty<PhotoMatchCandidate>(),
                note = "Fotograf goruntu karsilastirmasi icin yeterli ayrinti icermiyor."
            });

        var opposite = source.ReportType == ReportType.Lost
            ? ReportType.Found : ReportType.Lost;
        // Pilot-scale bounded scan; use persisted precomputed hashes for scale.
        var candidates = await db.Reports.AsNoTracking()
            .Where(r => r.Status == ReportStatus.Active && !r.IsHidden &&
                r.ReportType == opposite && r.OwnerId != userId)
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(200).Select(r => new { r.Id, r.Category }).ToListAsync(ct);

        string category = MatchingService.Normalize(source.Category);
        var matches = new List<PhotoMatchCandidate>();
        foreach (var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            if (MatchingService.Normalize(candidate.Category) != category)
                continue;

            var candidateHash = PhotoSimilarity.TryFingerprint(storage.FullPath(candidate.Id));
            if (candidateHash is null || !PhotoSimilarity.HasUsableTexture(candidateHash))
                continue;

            double score = PhotoSimilarity.Score(sourceHash, candidateHash);
            if (score >= minSimilarity)
                matches.Add(new PhotoMatchCandidate(candidate.Id, score));
        }

        var ranked = matches.OrderByDescending(x => x.Similarity)
            .Take(limit).ToArray();
        return Results.Ok(new
        {
            matches = ranked,
            method = "difference_hash_rgb_v1",
            note = "Benzerlik puani sahiplik kaniti veya esyanin ayni oldugu garantisi degildir."
        });
    }

    private static async Task<IResult> DeleteAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        PhotoStorage storage, CancellationToken ct)
    {
        if (!await IsOwnerAsync(id, principal, db, ct)) return Results.NotFound();
        return storage.Delete(id) ? Results.NoContent() : Results.NotFound();
    }
}
