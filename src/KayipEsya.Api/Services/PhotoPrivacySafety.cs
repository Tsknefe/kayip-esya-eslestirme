using System.Text.Json;

namespace KayipEsya.Api.Services;

/// <summary>
/// Only a conservative, advisory assessment. A local vision model cannot certify
/// that an image contains no private data. This never reads out or returns text
/// from a photographed document and never authorizes photo publication.
/// </summary>
public static class PhotoPrivacySafety
{
    public sealed record Warning(string Code, string Message);

    public sealed record Assessment(
        bool RequiresReview,
        bool PotentialRiskDetected,
        string Status,
        Warning[] Warnings,
        string Note);

    private static readonly (string Key, string Code, string Message)[] Signals =
    [
        ("identityDocument", "identity_document", "Kimlik veya resmi belge gorunuyor olabilir."),
        ("studentCard", "student_card", "Ogrenci veya personel karti gorunuyor olabilir."),
        ("personFace", "person_face", "Bir kisinin yuzu gorunuyor olabilir."),
        ("qrCode", "qr_code", "QR kod gorunuyor olabilir."),
        ("barcode", "barcode", "Barkod gorunuyor olabilir."),
        ("personalText", "personal_text", "Iletisim veya kisisel bilgi iceren metin gorunuyor olabilir."),
        ("paymentCard", "payment_card", "Odeme karti veya banka bilgisi gorunuyor olabilir."),
        ("licensePlate", "license_plate", "Arac plakasi gorunuyor olabilir.")
    ];

    public static Assessment FromModelJson(string modelJson)
    {
        using var doc = JsonDocument.Parse(modelJson);
        JsonElement root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid photo privacy result.");

        List<Warning> warnings = [];
        // Fail closed on missing or malformed answers. In particular, an absent
        // field must not silently mean "no risk".
        foreach (var (key, code, message) in Signals)
        {
            if (!root.TryGetProperty(key, out var flag) ||
                flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new InvalidDataException("Incomplete photo privacy result.");
            if (flag.GetBoolean())
                warnings.Add(new Warning(code, message));
        }

        // Do not accept additional free-text model output (which could echo PII).
        if (root.EnumerateObject().Count() != Signals.Length)
            throw new InvalidDataException("Unexpected photo privacy fields.");

        return new Assessment(
            RequiresReview: true,
            PotentialRiskDetected: warnings.Count != 0,
            Status: warnings.Count == 0 ? "no_obvious_risk_detected" : "potential_risk",
            Warnings: warnings.ToArray(),
            Note: warnings.Count == 0
                ? "Model belirgin bir risk saptamadi; bu fotografi guvenli ilan etmez. Yayinlamadan once elle kontrol edin."
                : "Hassas icerik olabilir. Fotografi baskalariyla paylasmadan once ilgili alanlari gizleyin veya farkli fotograf kullanin.");
    }
}
