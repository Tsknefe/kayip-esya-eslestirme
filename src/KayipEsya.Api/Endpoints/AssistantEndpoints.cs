using System.Security.Claims;
using KayipEsya.Api.Data;
using KayipEsya.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace KayipEsya.Api.Endpoints;

public sealed record AssistantMessageRequest(string? Text);
public sealed record PrivacyCheckRequest(string? Title, string? Description, string? LocationText);

public static class AssistantEndpoints
{
    public static IEndpointRouteBuilder MapAssistantEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/assistant/message", MessageAsync)
            .WithTags("Assistant")
            .RequireAuthorization();
        app.MapPost("/api/v1/assistant/privacy-check", PrivacyCheckAsync)
            .WithTags("Assistant").RequireAuthorization();
        app.MapPost("/api/v1/assistant/draft", DraftAsync)
            .WithTags("Assistant").RequireAuthorization();
        app.MapPost("/api/v1/assistant/ai-message", AiMessageAsync)
            .WithTags("Assistant").RequireAuthorization()
            .RequireRateLimiting("local-ai");
        return app;
    }

    private static async Task<IResult> AiMessageAsync(
        AssistantMessageRequest request, ClaimsPrincipal principal, AppDbContext db,
        LocalAiService ai, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();
        string text = request.Text?.Trim() ?? "";
        if (text.Length is < 2 or > 500)
            return Results.BadRequest(new { message = "Mesaj 2-500 karakter olmali." });

        int ownCount = await db.Reports.AsNoTracking()
            .CountAsync(r => r.OwnerId == userId, ct);
        // AI receives only the message and the authenticated user's report count.
        // Existing deterministic guidance remains the safe fallback.
        return Results.Ok(await ai.ReplyAsync(text, ownCount, ct));
    }

    // Suggest warnings only; never stores or echoes sensitive user text.
    private static IResult PrivacyCheckAsync(
        PrivacyCheckRequest request, ClaimsPrincipal principal)
    {
        if (!CurrentUser.TryGetId(principal, out _))
            return Results.Unauthorized();
        if (request.Title?.Length > 120 || request.Description?.Length > 2000 ||
            request.LocationText?.Length > 140)
            return Results.BadRequest(new { message = "Gecersiz alan uzunlugu." });
        return Results.Ok(SensitiveContentGuard.Analyze(
            request.Title, request.Description, request.LocationText));
    }

    private static IResult DraftAsync(
        AssistantMessageRequest request, ClaimsPrincipal principal)
    {
        if (!CurrentUser.TryGetId(principal, out _))
            return Results.Unauthorized();
        string transcript = request.Text?.Trim() ?? "";
        if (transcript.Length is < 2 or > 500)
            return Results.BadRequest(new { message = "Metin 2-500 karakter olmali." });
        return Results.Ok(SpokenReportParser.Parse(transcript));
    }

    private static async Task<IResult> MessageAsync(
        AssistantMessageRequest request, ClaimsPrincipal principal,
        AppDbContext db, CancellationToken ct)
    {
        if (!CurrentUser.TryGetId(principal, out Guid userId))
            return Results.Unauthorized();

        string message = request.Text?.Trim() ?? "";
        if (message.Length is < 2 or > 500)
            return Results.BadRequest(new { message = "Mesaj 2-500 karakter olmali." });

        int ownReports = await db.Reports.AsNoTracking()
            .CountAsync(r => r.OwnerId == userId, ct);
        return Results.Ok(AssistantGuide.Respond(message, ownReports));
    }
}
