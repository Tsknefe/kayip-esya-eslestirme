using System.Text.RegularExpressions;

namespace KayipEsya.Api.Services;

/// <summary>
/// A conservative, deterministic pre-publication privacy warning system.
/// It never returns detected personal data, only finding codes.
/// Not a replacement for image OCR, human review or legal assessment.
/// </summary>
public static partial class SensitiveContentGuard
{
    public sealed record Warning(string Field, string Code);
    public sealed record Assessment(bool RequiresReview, Warning[] Warnings,
        string Note = "Bu otomatik kontrol tum hassas bilgileri yakalayamaz. Fotograflari ve aciklamayi yayinlamadan once kontrol edin.");

    [GeneratedRegex(@"(?<![\w.])[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}(?![\w.])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Email();

    [GeneratedRegex(@"(?<!\d)(?:(?:\+90|0090|0)\s*)?5\d{2}[\s().-]*\d{3}[\s().-]*\d{2}[\s().-]*\d{2}(?!\d)",
        RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex MobilePhone();

    [GeneratedRegex(@"(?<![A-Z0-9])TR\s*\d{2}(?:\s*\d{4}){5}\s*\d{2}(?![A-Z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Iban();

    [GeneratedRegex(@"(?<!\d)\d{11}(?!\d)",
        RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex ElevenDigits();

    public static Assessment Analyze(string? title, string? description, string? location)
    {
        var warnings = new List<Warning>();
        Check("title", title, warnings);
        Check("description", description, warnings);
        Check("location", location, warnings);
        return new Assessment(warnings.Count != 0, warnings.ToArray());
    }

    private static void Check(string field, string? value, List<Warning> warnings)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        // Cap processing independently of the HTTP request validation.
        string text = value.Length > 2200 ? value[..2200] : value;
        if (Email().IsMatch(text)) warnings.Add(new(field, "possible_email"));
        if (MobilePhone().IsMatch(text)) warnings.Add(new(field, "possible_phone"));
        if (Iban().IsMatch(text)) warnings.Add(new(field, "possible_iban"));
        foreach (Match m in ElevenDigits().Matches(text))
        {
            if (!IsTurkishIdentityNumber(m.Value)) continue;
            warnings.Add(new(field, "possible_tckn"));
            break;
        }
    }

    public static bool IsTurkishIdentityNumber(string value)
    {
        if (value.Length != 11 || value[0] == '0') return false;
        Span<int> a = stackalloc int[11];
        for (int i = 0; i < 11; i++)
        {
            if (value[i] is < '0' or > '9') return false;
            a[i] = value[i] - '0';
        }
        int odd = a[0] + a[2] + a[4] + a[6] + a[8];
        int even = a[1] + a[3] + a[5] + a[7];
        return ((odd * 7 - even) % 10 + 10) % 10 == a[9]
            && a[..10].ToArray().Sum() % 10 == a[10];
    }
}
