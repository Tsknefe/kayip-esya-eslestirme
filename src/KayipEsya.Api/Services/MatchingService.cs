using System.Globalization;
using System.Text;
using KayipEsya.Api.Models;

namespace KayipEsya.Api.Services;

// Explainable baseline; not an ML model and not ownership verification.
public static class MatchingService
{
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        string decomposed = text.Trim().Replace('ı', 'i')
            .Normalize(NormalizationForm.FormD).ToLowerInvariant();
        var chars = new StringBuilder();
        foreach (char ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                continue;
            chars.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }
        return string.Join(' ', chars.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static readonly HashSet<string> GenericWords = new(StringComparer.Ordinal)
    {
        "esya", "esyam", "esyami", "item", "object", "cihaz", "cihazi", "device",
        "elektronik", "electronics", "bilinmeyen", "unknown", "diger", "other",
        "kayip", "lost", "bulunan", "found", "bulundu", "buldum", "kaybettim",
        "marka", "markali", "brand", "model", "renk", "renkli", "color", "colour",
        "bir", "olan", "icin", "with", "from", "this", "that", "here", "there",
        "siyah", "beyaz", "kirmizi", "mavi", "yesil", "gri", "pembe", "turuncu", "mor", "sari",
        "black", "white", "red", "blue", "green", "gray", "grey", "pink", "yellow", "orange",
        "yeni", "eski", "buyuk", "kucuk", "large", "small", "kablosuz", "wireless", "bluetooth",
        "plastik", "metal", "plastic", "ahsap", "wood", "wooden", "kumas", "fabric",
        "deri", "leather", "dijital", "digital", "kampus", "campus", "kutuphane", "library"
    };

    public static double Similarity(ItemReport left, ItemReport right) =>
        TrySimilarity(left, right) ?? 0;

    // Null means insufficient or incompatible item evidence. Only eligible
    // pairs proceed to text ranking, photo blending or claim eligibility.
    public static double? TrySimilarity(ItemReport left, ItemReport right)
    {
        if (left.ReportType == right.ReportType) return null;
        var pair = Assess(left, right);
        if (pair.Type == CategoryCompatibility.Evidence.Conflict) return null;

        double time = 0;
        if (left.OccurredAtUtc != default && right.OccurredAtUtc != default)
        {
            double timeHours = Math.Abs((left.OccurredAtUtc - right.OccurredAtUtc).TotalHours);
            time = Math.Max(0, 1 - timeHours / (7 * 24));
        }
        double title = TokenSimilarity(pair.LeftTitle, pair.RightTitle);
        // The description uses part of the existing text budget and contributes
        // only when both reports contain meaningful words beyond their titles.
        bool descriptionsAvailable = pair.LeftDescription.Count > 0 && pair.RightDescription.Count > 0;
        double text = descriptionsAvailable
            ? 0.10 * title + 0.05 * TokenSimilarity(pair.LeftDescription, pair.RightDescription)
            : 0.15 * title;
        double score = (pair.Type == CategoryCompatibility.Evidence.Known ? 0.30 : 0.22)
            + 0.17 * Same(left.Color, right.Color)
            + 0.12 * Same(left.Brand, right.Brand)
            + 0.16 * TokenSimilarity(SplitTerms(Attribute(left.LocationText)), SplitTerms(Attribute(right.LocationText)))
            + text
            + 0.10 * time;
        return Math.Round(score, 4);
    }

    internal static bool HasItemEvidence(ItemReport left, ItemReport right) =>
        Assess(left, right).Type != CategoryCompatibility.Evidence.Conflict;

    private sealed record PairEvidence(CategoryCompatibility.Evidence Type,
        HashSet<string> LeftTitle, HashSet<string> RightTitle,
        HashSet<string> LeftDescription, HashSet<string> RightDescription);

    private static PairEvidence Assess(ItemReport left, ItemReport right)
    {
        var (type, leftWords, rightWords) =
            CategoryCompatibility.Compare(left.Category, left.Title, right.Category, right.Title);
        if (type == CategoryCompatibility.Evidence.Conflict)
            return new(type, [], [], [], []);

        // Brand and colour already have their own weights, even if copied into
        // both free-text fields.
        var metadata = Terms(left.Brand);
        metadata.UnionWith(Terms(right.Brand));
        metadata.UnionWith(Terms(left.Color));
        metadata.UnionWith(Terms(right.Color));
        var lt = leftWords.ToHashSet(StringComparer.Ordinal);
        var rt = rightWords.ToHashSet(StringComparer.Ordinal);
        lt.ExceptWith(metadata);
        rt.ExceptWith(metadata);
        var ld = DescriptionTerms(left.Description);
        var rd = DescriptionTerms(right.Description);
        ld.ExceptWith(metadata);
        rd.ExceptWith(metadata);
        var titles = Terms(left.Title);
        titles.UnionWith(Terms(right.Title));
        ld.ExceptWith(titles);
        rd.ExceptWith(titles);
        ld.RemoveWhere(word => !Meaningful(word));
        rd.RemoveWhere(word => !Meaningful(word));

        if (ConflictingModelCodes(lt, rt) ||
            (type == CategoryCompatibility.Evidence.Unknown && !HasUnknownEvidence(lt, rt, ld, rd)))
            type = CategoryCompatibility.Evidence.Conflict;
        return new(type, lt, rt, ld, rd);
    }

    internal static bool ConflictingModelCodes(IEnumerable<string> left, IEnumerable<string> right)
    {
        // Compare explicit letter+number identifiers only when both titles supply one.
        // Standalone numbers and units such as 64GB are insufficient.
        var codes = left.Where(LooksLikeModelCode).ToHashSet(StringComparer.Ordinal);
        var other = right.Where(LooksLikeModelCode).ToHashSet(StringComparer.Ordinal);
        return codes.Count > 0 && other.Count > 0 && !codes.Overlaps(other);
    }

    private static bool LooksLikeModelCode(string word)
    {
        int i = 0;
        while (i < word.Length && word[i] is >= 'a' and <= 'z') i++;
        return i > 0 && word.Length - i >= 2 && word.AsSpan(i).IndexOfAnyExceptInRange('0', '9') < 0;
    }

    private static bool Meaningful(string word) =>
        word.Length >= 4 && word.Any(char.IsLetter) && !GenericWords.Contains(word);

    internal static bool HasUnknownEvidence(IEnumerable<string> left, IEnumerable<string> right,
        HashSet<string> leftDescription, HashSet<string> rightDescription)
    {
        var lt = left.Where(Meaningful).ToHashSet(StringComparer.Ordinal);
        var rt = right.Where(Meaningful).ToHashSet(StringComparer.Ordinal);
        int shared = lt.Intersect(rt).Count();
        // Shared brand, colour, location or date cannot establish a type.
        // Require strong title overlap or independent corroborating details.
        return (shared >= 2 && TokenSimilarity(lt, rt) >= 2.0 / 3)
            || (shared >= 1 && leftDescription.Intersect(rightDescription).Count() >= 2 &&
                TokenSimilarity(leftDescription, rightDescription) >= 0.50);
    }

    // Legacy descriptions can predate the report privacy preflight. Never use
    // content detected by that guard as a similarity signal.
    private static HashSet<string> DescriptionTerms(string? description) =>
        SensitiveContentGuard.Analyze(null, description, null).RequiresReview
            ? [] : Terms(description);

    private static HashSet<string> Terms(string? text) => SplitTerms(Normalize(text));

    private static HashSet<string> SplitTerms(string normalized) =>
        normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

    private static string Attribute(string? value) => Normalize(value) switch
    {
        "bilinmiyor" or "belirtilmemis" or "unknown" or "unspecified" or "n a" or "none" or "yok" => "",
        var normalized => normalized
    };

    private static double Same(string? a, string? b)
    {
        string x = Attribute(a), y = Attribute(b);
        return x.Length > 0 && x == y ? 1 : 0;
    }

    private static double TokenSimilarity(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 || b.Count == 0) return 0;
        int overlap = a.Intersect(b).Count();
        return overlap / (double)(a.Count + b.Count - overlap);
    }
}
