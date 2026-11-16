using KayipEsya.Api.Models;

namespace KayipEsya.Api.Services;

/// <summary>
/// Bounded, deterministic taxonomy for legacy broad categories. It does not
/// infer a type from a brand, colour, image, description or another user's data.
/// </summary>
public static class CategoryCompatibility
{
    public sealed record Suggestion(
        string Code, string? Category, bool RequiresConfirmation, string Note);

    private sealed record Kind(string Id, string Group, string Label, string[] CategoryAliases, string[] TitleTokens);
    private static readonly Kind[] KnownKinds =
    [
        new("headphones", "electronics", "Kulaklık",
            ["kulaklik", "kulakliklar", "kulakliklari"],
            ["kulaklik", "kulakligi", "kulakliklar", "kulakliklari",
             "kulakligim", "kulakligimi", "earbuds", "airpods"]),
        new("phone", "electronics", "Telefon",
            ["telefon", "cep telefonu", "akilli telefon"],
            ["telefon", "telefonu", "telefonum", "telefonumu", "iphone"]),
        new("computer", "electronics", "Bilgisayar",
            ["bilgisayar", "laptop", "dizustu bilgisayar"],
            ["bilgisayar", "bilgisayari", "bilgisayarim", "laptop",
             "notebook", "macbook"]),
        new("tablet", "electronics", "Tablet",
            ["tablet", "tablet bilgisayar"],
            ["tablet", "tableti", "tabletim", "ipad"]),
        new("wallet", "personal", "Cüzdan",
            ["cuzdan", "cuzdanlar"],
            ["cuzdan", "cuzdani", "cuzdanim", "cuzdanimi"]),
        new("keys", "personal", "Anahtar",
            ["anahtar", "anahtarlar"],
            ["anahtar", "anahtari", "anahtarim", "anahtarimi", "anahtarlar"]),
        new("bag", "personal", "Çanta",
            ["canta", "cantalar"],
            ["canta", "cantasi", "cantam", "cantami"])
    ];

    private static string[] Tokens(string? text) =>
        MatchingService.Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static readonly string[] AccessoryTokens =
        ["kilif", "kilifi", "kutusu", "kutum", "stand", "standi",
         "askisi", "kabi", "case", "holder"];

    private static bool HasAccessory(string[] tokens) =>
        tokens.Any(t => AccessoryTokens.Contains(t, StringComparer.Ordinal));

    private static Kind? TitleKind(string? title)
    {
        var tokens = Tokens(title);
        if (HasAccessory(tokens)) return null;
        var detected = KnownKinds
            .Where(k => k.TitleTokens.Any(token => tokens.Contains(token, StringComparer.Ordinal)))
            .Take(2).ToArray();
        return detected.Length == 1 ? detected[0] : null;
    }

    private static bool IsAmbiguous(string? title)
    {
        var tokens = Tokens(title);
        return KnownKinds.Count(k => k.TitleTokens.Any(t => tokens.Contains(t, StringComparer.Ordinal))) > 1;
    }

    private static (string Group, Kind? Specific, bool Broad)? ParseCategory(string? category)
    {
        string label = MatchingService.Normalize(category);
        if (label is "elektronik" or "elektronik esya" or "elektronik cihaz" or "elektronik cihazlar")
            return ("electronics", null, true);
        if (label is "kisisel esya" or "kisisel esyalar")
            return ("personal", null, true);
        foreach (var kind in KnownKinds)
            if (kind.CategoryAliases.Contains(label, StringComparer.Ordinal))
                return (kind.Group, kind, false);
        return null;
    }

    /// <summary>
    /// No broad-to-specific match without an unambiguous explicit item-type
    /// token in the BROAD report title. Same-category legacy reports remain
    /// compatible, except when two explicit broad-title types conflict.
    /// </summary>
    public static bool AreCompatible(ItemReport left, ItemReport right) =>
        AreCompatible(left.Category, left.Title, right.Category, right.Title);

    public static bool AreCompatible(
        string? categoryA, string? titleA, string? categoryB, string? titleB)
    {
        string a = MatchingService.Normalize(categoryA);
        string b = MatchingService.Normalize(categoryB);
        if (a.Length == 0 || b.Length == 0) return false;
        var left = ParseCategory(a);
        var right = ParseCategory(b);
        if (left is null || right is null)
            return a == b; // unknown legacy labels keep exact-match behaviour
        if (left.Value.Group != right.Value.Group) return false;

        var lKind = left.Value.Broad ? TitleKind(titleA) : left.Value.Specific;
        var rKind = right.Value.Broad ? TitleKind(titleB) : right.Value.Specific;

        if (!left.Value.Broad && !right.Value.Broad)
            return left.Value.Specific!.Id == right.Value.Specific!.Id;

        // Explicit category and explicit different title type contradict each
        // other. Do not use that report as proof for a broad-to-specific bridge.
        if ((!left.Value.Broad && (IsAmbiguous(titleA) ||
            TitleKind(titleA) is { } titleLeft && titleLeft.Id != left.Value.Specific!.Id)) ||
            (!right.Value.Broad && (IsAmbiguous(titleB) ||
            TitleKind(titleB) is { } titleRight && titleRight.Id != right.Value.Specific!.Id)))
            return false;
        if (left.Value.Broad && right.Value.Broad)
        {
            // Generic-to-generic is only possible when there is no explicit
            // disagreement or ambiguity in the declared item types.
            if (IsAmbiguous(titleA) || IsAmbiguous(titleB)) return false;
            // Two vague broad categories cannot establish a meaningful
            // object-type match; require one explicit shared item type in EACH.
            return lKind is not null && rKind is not null && lKind.Id == rKind.Id;
        }

        if (left.Value.Broad && (IsAmbiguous(titleA) || lKind is null)) return false;
        if (right.Value.Broad && (IsAmbiguous(titleB) || rKind is null)) return false;
        return lKind is not null && rKind is not null && lKind.Id == rKind.Id;
    }

    public static Suggestion SuggestFromTitle(string? title)
    {
        if (IsAmbiguous(title))
            return new("ambiguous", null, true,
                "Birden fazla eşya türü geçiyor. Kategoriyi kendiniz belirleyin.");
        var kind = TitleKind(title);
        return kind is null
            ? new("unknown", null, true,
                "Başlıktan güvenilir kategori önerisi çıkarılamadı.")
            : new("suggestion", kind.Label, true,
                "Başlıkta eşya türü bulundu. Öneri kesin değildir; uygulamadan önce kontrol edin.");
    }
}
