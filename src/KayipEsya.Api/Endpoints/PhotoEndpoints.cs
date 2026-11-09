using System.Security.Claims;
using KayipEsya.Api.Data;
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
        photos.MapPost("/", UploadAsync);
        photos.MapGet("/", GetAsync);
        photos.MapGet("/thumbnail", ThumbnailAsync);
        photos.MapGet("/analyze", AnalyzeAsync);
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

    private static async Task<IResult> UploadAsync(
        Guid id, HttpRequest request, ClaimsPrincipal principal,
        AppDbContext db, PhotoStorage storage, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out var userId))
            return Results.Unauthorized();

        if (!await IsOwnerAsync(id, principal, db, ct))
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
        return status switch
        {
            PhotoSaveStatus.Saved => Results.Created(
                $"/api/v1/reports/{id}/photo",
                new
                {
                    reportId = id,
                    contentType = "image/jpeg",
                    photoUrl = $"/api/v1/reports/{id}/photo",
                    thumbnailUrl = $"/api/v1/reports/{id}/photo/thumbnail"
                }),
            PhotoSaveStatus.AlreadyExists => Results.Conflict(new
                { message = "Bu bildirim icin bir fotograf zaten var. Once silmelisin." }),
            PhotoSaveStatus.TooLarge =>
                Results.StatusCode(StatusCodes.Status413PayloadTooLarge),
            _ => Results.BadRequest(new
                { message = "Yalnizca gecerli JPEG, PNG veya WebP fotograf kabul edilir." })
        };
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

    private static async Task<IResult> AnalyzeAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        PhotoStorage storage, CancellationToken ct)
    {
        if (!await IsOwnerAsync(id, principal, db, ct)) return Results.NotFound();
        string path = storage.FullPath(id);
        if (!File.Exists(path)) return Results.NotFound();
        return Results.Ok(PhotoColorAnalyzer.Analyze(path));
    }

    private static async Task<IResult> DeleteAsync(
        Guid id, ClaimsPrincipal principal, AppDbContext db,
        PhotoStorage storage, CancellationToken ct)
    {
        if (!await IsOwnerAsync(id, principal, db, ct)) return Results.NotFound();
        return storage.Delete(id) ? Results.NoContent() : Results.NotFound();
    }
}
