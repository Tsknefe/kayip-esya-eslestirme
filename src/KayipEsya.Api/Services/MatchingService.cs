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

    public static double Similarity(ItemReport left, ItemReport right)
    {
        if (left.ReportType == right.ReportType ||
            Normalize(left.Category) != Normalize(right.Category)) return 0;

        double timeHours = Math.Abs((left.OccurredAtUtc - right.OccurredAtUtc).TotalHours);
        double time = Math.Max(0, 1 - timeHours / (7 * 24));
        double score = 0.30
            + 0.17 * Same(left.Color, right.Color)
            + 0.12 * Same(left.Brand, right.Brand)
            + 0.16 * TokenSimilarity(left.LocationText, right.LocationText)
            + 0.15 * TokenSimilarity(left.Title, right.Title)
            + 0.10 * time;
        return Math.Round(score, 4);
    }

    private static double Same(string? a, string? b)
    {
        string x = Normalize(a), y = Normalize(b);
        return x.Length > 0 && x == y ? 1 : 0;
    }

    private static double TokenSimilarity(string? a, string? b)
    {
        var x = Normalize(a).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var y = Normalize(b).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (x.Count == 0 || y.Count == 0) return 0;
        int union = x.Union(y).Count();
        return x.Intersect(y).Count() / (double)union;
    }
}
