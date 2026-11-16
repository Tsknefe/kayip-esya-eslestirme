using System.Collections.Frozen;

namespace KayipEsya.Api.Services;

/// <summary>
/// Deterministic check of *user-entered* title and brand. This is not image
/// recognition and never verifies an item's actual brand.
/// Matching uses complete normalized words, not arbitrary substrings.
/// </summary>
public static class ReportBrandConsistency
{
    public sealed record Assessment(
        string Status, string? TitleBrand, string? EnteredBrand,
        bool RequiresCorrection, string Message);

    private static readonly string[] KnownBrandNames =
    [
        "JBL", "Samsung", "Sony", "Apple", "Beats", "Anker",
        "Huawei", "Xiaomi", "Lenovo", "Logitech", "Bose",
        "Skullcandy", "Philips", "Sennheiser", "Marshall",
        "Jabra", "QCY", "Baseus", "Haylou", "Realme"
    ];

    private static readonly FrozenDictionary<string, string> KnownBrands =
        KnownBrandNames.ToFrozenDictionary(
            MatchingService.Normalize, static name => name, StringComparer.Ordinal);

    public static Assessment Inspect(string? title, string? brand)
    {
        string normalizedTitle = MatchingService.Normalize(title);
        string normalizedBrand = MatchingService.Normalize(brand);
        string[] words = normalizedTitle.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var matches = words.Distinct(StringComparer.Ordinal)
            .Where(KnownBrands.ContainsKey).Select(x => KnownBrands[x]).ToArray();

        if (matches.Length > 1)
            return new("ambiguous_title", null, brand, true,
                "Baslikta birden fazla marka adi var. Ilan sahibi basligi kontrol etmeli.");

        if (matches.Length == 0)
            return new("not_verifiable", null, brand, false,
                "Basliktan bilinen bir marka tespit edilemedi. Bu, fotograf markasinin dogrulandigi anlamina gelmez.");

        string detected = matches[0];
        if (normalizedBrand.Length == 0)
            return new("brand_missing", detected, brand, true,
                "Baslikta marka adi var fakat marka alani bos. Iki alani birlikte kontrol edin.");

        string brandToken = normalizedBrand.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        if (brandToken == MatchingService.Normalize(detected))
            return new("match", detected, brand, false,
                "Baslik ve marka alani metinsel olarak uyumlu. Fotograf dogrulamasi yapilmadi.");

        return new("possible_conflict", detected, brand, true,
            "Ilan basligindaki marka ile marka alani farkli. Iki alani birlikte duzeltin.");
    }
}
