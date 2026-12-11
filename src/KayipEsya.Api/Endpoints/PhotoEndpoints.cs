using System.Security.Claims;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Endpoints;

public sealed record PrepareShareRequest(PhotoMaskRectangle[]? Rectangles);
public sealed record PublishShareRequest(bool ConfirmManualReview);
public sealed record BrandFocusRequest(double X, double Y, double Width, double Height);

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
        photos.MapPost("/brand-focus", BrandFocusAsync).RequireRateLimiting("photo-brand");
        photos.MapPost("/privacy-check", PrivacyCheckAsync).RequireRateLimiting("local-ai");
        photos.MapGet("/similar", SimilarAsync);
        photos.MapPost("/share/prepare", PrepareShareAsync).RequireRateLimiting("photo-share");
        photos.MapGet("/share/preview", PreviewShareAsync);
        photos.MapPost("/share/publish", PublishShareAsync).RequireRateLimiting("photo-share");
        photos.MapPost("/share/revoke", RevokeShareAsync);
        photos.MapGet("/shared", GetSharedAsync);
        app.MapGet("/api/v1/photos/capabilities", Capabilities)
            .RequireAuthorization().WithTags("Photos");
        photos.MapDelete("/", DeleteAsync);
        return app;
    }

    // UI information only. Server processing gates remain authoritative.
    private static IResult Capabilities(HttpContext http, LocalAiService ai,
        IConfiguration configuration)
    {
        http.Response.Headers.CacheControl = "no-store, private";
        bool blocked = ai.PhotoProcessingBlocked;
        return Results.Ok(new
        {
            analysisAvailable = !blocked && ai.Enabled,
            locationPublicationAvailable = !PrivacyProcessingBoundary.Blocks(configuration),
            reason = blocked ? "approval_required" : ai.Enabled ? "available" : "disabled"
        });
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
        AppDbContext db, PhotoStorage storage, PhotoShareService shares, LocalAiService ai,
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

        var status = await shares.SaveOriginalAsync(id, file, ct);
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
            aiStatus = ai.Enabled && !ai.PhotoProcessingBlocked ? "unavailable" : "disabled";
            if (ai.Enabled && !ai.PhotoProcessingBlocked)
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
        if (ai.PhotoProcessingBlocked)
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                title: "Approved photo processing authorization is unavailable.");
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

    // Focused brand inspection is owner-only and advisory. A smaller region
    // helps when a real logo is legible; it is not OCR or guaranteed recognition.
    private static async Task<IResult> BrandFocusAsync(
        Guid id, BrandFocusRequest request, ClaimsPrincipal principal,
        AppDbContext db, PhotoStorage storage, LocalAiService ai,
        CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();
        bool owner = await db.Reports.AsNoTracking().AnyAsync(
            r => r.Id == id && r.OwnerId == userId, ct);
        if (!owner) return Results.NotFound();

        var region = new PhotoBrandFocus.Region(
            request.X, request.Y, request.Width, request.Height);
        if (!PhotoBrandFocus.IsValid(region))
            return Results.BadRequest(new { message = "Marka bolgesi gecersiz." });
        if (ai.PhotoProcessingBlocked)
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                title: "Approved photo processing authorization is unavailable.");
        if (!ai.Enabled)
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Local brand vision model is unavailable.");

        string path = storage.FullPath(id);
        if (!File.Exists(path)) return Results.NotFound();
        try
        {
            byte[] crop = PhotoBrandFocus.CreateFocusedJpeg(path, region);
            var suggestion = await ai.InspectBrandFocusAsync(crop, ct);
            return Results.Ok(suggestion);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Local brand inspection unavailable.");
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
        if (ai.PhotoProcessingBlocked)
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                title: "Approved photo processing authorization is unavailable.");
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
        PhotoStorage storage, IConfiguration configuration, CancellationToken ct)
    {
        if (!await IsOwnerAsync(id, principal, db, ct)) return Results.NotFound();
        if (PrivacyPhotoProcessingBoundary.Blocks(configuration))
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                title: "Approved photo processing authorization is unavailable.");
        string path = storage.FullPath(id);
        if (!File.Exists(path)) return Results.NotFound();
        return Results.Ok(PhotoColorAnalyzer.Analyze(path));
    }

    // Visual similarity is a candidate signal only, never a probability of ownership.
    // No candidate photo bytes or filenames are returned to the requester.
    private sealed record PhotoMatchCandidate(Guid ReportId, double Similarity);

    private static async Task<IResult> SimilarAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        PhotoStorage storage, IConfiguration configuration, CancellationToken ct,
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

        if (PrivacyPhotoProcessingBoundary.Blocks(configuration))
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                title: "Approved photo processing authorization is unavailable.");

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


    // A private, physically redacted JPEG is created. No publication takes place.
    private static async Task<IResult> PrepareShareAsync(
        Guid id, PrepareShareRequest request, ClaimsPrincipal principal,
        AppDbContext db, PhotoShareService shares, CancellationToken ct)
    {
        if (!await IsOwnerAsync(id, principal, db, ct)) return Results.NotFound();
        if (!PhotoShareService.ValidRegions(request.Rectangles))
            return Results.BadRequest(new { message = "Maskeleme alanlari gecersiz (en fazla 24)." });
        try
        {
            var result = await shares.PrepareAsync(id, request.Rectangles!, ct);
            return Results.Ok(new
            {
                width = result.Width,
                height = result.Height,
                maskedAreas = result.MaskedAreas,
                status = "private_draft",
                note = "Maskeleme dogrudan JPEG piksellerine uygulandi. Fotograf HENUZ paylasilmadi."
            });
        }
        catch (FileNotFoundException) { return Results.NotFound(); }
        catch (ArgumentException)
        {
            return Results.BadRequest(new { message = "Gecersiz maskeleme koordinatlari." });
        }
        catch (InvalidDataException)
        {
            return Results.BadRequest(new { message = "Gecersiz veya cok buyuk fotograf." });
        }
    }

    private static async Task<IResult> PreviewShareAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        PhotoShareService shares, HttpContext context, CancellationToken ct)
    {
        if (!await IsOwnerAsync(id, principal, db, ct)) return Results.NotFound();
        var bytes = await shares.ReadDraftAsync(id, ct);
        if (bytes is null) return Results.NotFound();
        context.Response.Headers.CacheControl = "no-store, private";
        return Results.File(bytes, "image/jpeg");
    }

    // Explicit manual owner acknowledgement AND fresh model scan of exact draft bytes.
    // Risky or unscannable photos are NOT published.
    private static async Task<IResult> PublishShareAsync(
        Guid id, PublishShareRequest request, ClaimsPrincipal principal,
        AppDbContext db, PhotoShareService shares, LocalAiService ai,
        CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid ownerId))
            return Results.Unauthorized();

        var report = await db.Reports.AsNoTracking().FirstOrDefaultAsync(
            r => r.Id == id && r.OwnerId == ownerId, ct);
        if (report is null) return Results.NotFound();

        if (report.Status != ReportStatus.Active || report.IsHidden)
            return Results.Conflict(new { message = "Yalnizca gorunur aktif ilanlar fotograf paylasabilir." });
        if (!request.ConfirmManualReview)
            return Results.BadRequest(new
            { message = "Fotograf sahibi manuel inceleme onayi vermeli." });
        if (ai.PhotoProcessingBlocked)
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                title: "Approved photo processing authorization is unavailable.");
        if (!ai.Enabled)
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Fotograf paylasimi icin gizlilik modeli gerekli.");

        var snapshot = await shares.ReadDraftSnapshotAsync(id, ct);
        if (snapshot is null) return Results.NotFound();

        PhotoPrivacySafety.Assessment inspection;
        try { inspection = await ai.ScanPrivacyAsync(snapshot.Value.Bytes, ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Gizlilik incelemesi basarisiz. Fotograf paylasilmadi.");
        }

        if (inspection.PotentialRiskDetected)
            return Results.Conflict(new
            {
                message = "Olası hassas icerik algilandi. Maskele ve tekrar denetle.",
                warnings = inspection.Warnings
            });

        // The scan above binds to the bytes, not just to a report ID.
        if (!await shares.PublishIfUnchangedAsync(
                id, snapshot.Value.Bytes, snapshot.Value.Version, ct))
            return Results.Conflict(new { message = "Onizleme degisti; yeniden denetle." });

        return Results.Ok(new
        {
            status = "shared",
            sharedUrl = $"/api/v1/reports/{id}/photo/shared",
            note = "Yalnizca giris yapan kullanicilar gorebilir. Modelin risk bulmamasi mutlak guvenlik garantisi degildir."
        });
    }

    private static async Task<IResult> RevokeShareAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        PhotoShareService shares, CancellationToken ct)
    {
        if (!await IsOwnerAsync(id, principal, db, ct)) return Results.NotFound();
        await shares.RevokeAsync(id, ct);
        return Results.NoContent();
    }

    // Published copy is never an original photo. Report visibility is checked
    // on every request; unapproved drafts and hidden/resolved reports return 404.
    private static async Task<IResult> GetSharedAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        PhotoShareService shares, HttpContext context, IConfiguration configuration, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store, private";
        if (!CurrentUser.TryGetId(principal, out _)) return Results.Unauthorized();
        // No approved publication evidence exists yet. Do not reveal whether a
        // legacy shared file exists, including to the owner via this public route.
        if (PrivacyPhotoProcessingBoundary.Blocks(configuration))
            return Results.NotFound();
        bool visible = await db.Reports.AsNoTracking().AnyAsync(
            r => r.Id == id && r.Status == ReportStatus.Active && !r.IsHidden, ct);
        if (!visible) return Results.NotFound();
        var bytes = await shares.ReadSharedAsync(id, ct);
        if (bytes is null) return Results.NotFound();
        context.Response.Headers.CacheControl = "no-store, private";
        return Results.File(bytes, "image/jpeg");
    }

    private static async Task<IResult> DeleteAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        PhotoShareService shares, CancellationToken ct)
    {
        if (!await IsOwnerAsync(id, principal, db, ct)) return Results.NotFound();
        return await shares.DeleteAllAsync(id, ct)
            ? Results.NoContent() : Results.NotFound();
    }
}
