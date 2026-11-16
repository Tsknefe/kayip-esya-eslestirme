using System.Globalization;

namespace KayipEsya.Api.Services;

public sealed record SpokenReportDraft(
    string? ReportType,
    string? Category,
    string? Color,
    string? Brand,
    string? LocationText,
    string? SuggestedTitle,
    string[] MissingFields,
    string Note);

/// <summary>
/// Minimal offline Turkish transcript parser for draft-only assistance.
/// It makes no database changes and never guesses dates or identity.
/// The frontend remains responsible for speech-to-text and user confirmation.
/// </summary>
public static class SpokenReportParser
{
    private static readonly (string Stem, string Category)[] Categories =
    [
        ("kulakl", "Kulaklık"), ("cüzdan", "Cüzdan"), ("anahtar", "Anahtar"),
        ("telefon", "Telefon"), ("çant", "Çanta"), ("kart", "Kart"),
        ("kitap", "Kitap"), ("bilgisayar", "Bilgisayar"),
        ("şemsiye", "Şemsiye"), ("gözlük", "Gözlük"),
        ("saat", "Saat"), ("mont", "Mont")
    ];

    private static readonly (string Stem, string Name)[] Colors =
    [
        ("siyah", "Siyah"), ("beyaz", "Beyaz"), ("kırmızı", "Kırmızı"),
        ("mavi", "Mavi"), ("lacivert", "Lacivert"), ("yeşil", "Yeşil"),
        ("sarı", "Sarı"), ("mor", "Mor"), ("pembe", "Pembe"),
        ("turuncu", "Turuncu"), ("gri", "Gri"), ("kahverengi", "Kahverengi")
    ];

    private static readonly (string Stem, string Name)[] Locations =
    [
        ("kütüphan", "Kütüphane"), ("yemekhan", "Yemekhane"),
        ("kantin", "Kantin"), ("otopark", "Otopark"),
        ("sınıf", "Sınıf"), ("laboratuvar", "Laboratuvar"),
        ("spor salon", "Spor Salonu"), ("yurt", "Yurt")
    ];

    private static readonly (string Stem, string Name)[] Brands =
    [
        ("samsung", "Samsung"), ("sony", "Sony"), ("apple", "Apple"),
        ("xiaomi", "Xiaomi"), ("jbl", "JBL")
    ];

    public static SpokenReportDraft Parse(string transcript)
    {
        string text = transcript.Trim().ToLower(new CultureInfo("tr-TR"));
        string? type = ContainsAny(text, "kaybet", "kaybol", "bulamıyorum", "unuttum")
            ? "Lost"
            : ContainsAny(text, "buldum", "bulduk", "bulundu")
                ? "Found" : null;

        // More specific color labels are resolved before their shorter alternatives.
        string? category = Find(text, Categories);
        string? color = Find(text, Colors.OrderByDescending(x => x.Stem.Length));
        string? brand = Find(text, Brands);
        string? location = Find(text, Locations);
        string? title = category is null ? null :
            string.Join(" ", new[] { color, brand, category }
                .Where(s => !string.IsNullOrWhiteSpace(s)));

        List<string> missing = [];
        if (type is null) missing.Add("ReportType");
        if (category is null) missing.Add("Category");
        if (location is null) missing.Add("LocationText");
        // Date/time is deliberately never inferred from unstructured speech.
        missing.Add("OccurredAt");

        return new SpokenReportDraft(type, category, color, brand, location,
            title, missing.ToArray(),
            "Bu yalnizca bir taslaktir. Ses kaydi alinmaz; girilen metin analiz edilir. " +
            "Tarih, konum ve diger alanlari kullanici kontrol edip onaylamalidir.");
    }

    private static string? Find(
        string text, IEnumerable<(string Stem, string Name)> options) =>
        options.FirstOrDefault(x => text.Contains(x.Stem, StringComparison.Ordinal)).Name;

    private static bool ContainsAny(string text, params string[] terms) =>
        terms.Any(term => text.Contains(term, StringComparison.Ordinal));
}
