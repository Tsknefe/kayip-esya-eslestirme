using KayipEsya.Api.Models;

namespace KayipEsya.Api.Services;

/// <summary>
/// Advisory, read-only comparison between an owner's existing report and a
/// locally generated vision suggestion. Never treats AI output as ground truth.
/// No reports, photos, ownership claims or other data are modified.
/// </summary>
public static class PhotoReportConsistency
{
    public sealed record FieldCheck(
        string Field, string Status, string? ReportValue,
        string? SuggestedValue, string Message);

    public sealed record Result(
        bool RequiresUserReview, bool HasPotentialConflict,
        FieldCheck[] Fields, string Note);

    private static readonly Dictionary<string, string> ParentCategories = new()
    {
        ["kulaklik"] = "Elektronik",
        ["telefon"] = "Elektronik",
        ["bilgisayar"] = "Elektronik",
        ["cuzdan"] = "Kişisel Eşya",
        ["anahtar"] = "Kişisel Eşya",
        ["canta"] = "Kişisel Eşya",
        ["kart"] = "Kişisel Eşya",
        ["gozluk"] = "Kişisel Eşya",
        ["semsiye"] = "Kişisel Eşya",
        ["saat"] = "Kişisel Eşya",
        ["kitap"] = "Kitap / Kırtasiye",
        ["mont"] = "Giyim"
    };

    public static Result Compare(
        ItemReport report, LocalAiService.VisionSuggestion suggestion)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(suggestion);

        var category = CheckCategory(report.Category, suggestion.Category);
        var color = Check("color", report.Color, suggestion.Color);
        var brand = Check("brand", report.Brand, suggestion.Brand);
        var fields = new[] { category, color, brand };
        return new Result(
            RequiresUserReview: true,
            HasPotentialConflict: fields.Any(x => x.Status == "possible_conflict"),
            Fields: fields,
            Note: "Model sonucu kesin kanit degildir. Bilinmeyen alanlar uyumlu sayilmaz. " +
                  "Fotograf ile ilan bilgilerini kullanici kontrol etmelidir; veritabani otomatik degismez.");
    }

    private static FieldCheck CheckCategory(string? reportCategory, string? recognizedType)
    {
        if (string.IsNullOrWhiteSpace(recognizedType) ||
            MatchingService.Normalize(recognizedType) == "diger")
            return Unknown("category", reportCategory);

        string type = MatchingService.Normalize(recognizedType);
        string? parent = ParentCategories.GetValueOrDefault(type);
        string expected = parent ?? recognizedType;
        if (string.IsNullOrWhiteSpace(reportCategory))
            return Missing("category", recognizedType);

        string stored = MatchingService.Normalize(reportCategory);
        // Older reports may use the item type as the category.
        // Treat common singular/plural variants as the same parent category.
        string storedParent = stored == "kisisel esyalar" ? "kisisel esya" : stored;
        bool compatible = stored == type ||
            storedParent == MatchingService.Normalize(expected);
        return compatible
            ? Matched("category", reportCategory, recognizedType)
            : Conflict("category", reportCategory, recognizedType);
    }

    private static FieldCheck Check(string field, string? reported, string? proposed)
    {
        if (string.IsNullOrWhiteSpace(proposed))
            return Unknown(field, reported);
        if (string.IsNullOrWhiteSpace(reported))
            return Missing(field, proposed);
        return MatchingService.Normalize(reported) == MatchingService.Normalize(proposed)
            ? Matched(field, reported, proposed)
            : Conflict(field, reported, proposed);
    }

    private static FieldCheck Unknown(string field, string? reported) =>
        new(field, "unverified", reported, null,
            "Model bu alani tespit edemedi. Ilan bilgisi kullanici tarafindan kontrol edilmeli.");

    private static FieldCheck Missing(string field, string? proposed) =>
        new(field, "missing_in_report", null, proposed,
            "Ilanda bu alan yok. Model onerisi dogrulanmadan eklenmemeli.");

    private static FieldCheck Matched(string field, string? reported, string? proposed) =>
        new(field, "match", reported, proposed,
            "Model onerisi ve ilan alani birbiriyle uyumlu gorunuyor; dogrulama degildir.");

    private static FieldCheck Conflict(string field, string? reported, string? proposed) =>
        new(field, "possible_conflict", reported, proposed,
            "Model onerisi ve ilan alani farkli gorunuyor. Kullanici elle kontrol etmeli.");
}
