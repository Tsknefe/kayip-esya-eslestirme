using System.Security.Cryptography;
using System.Text;
using KayipEsya.Api.Models;

namespace KayipEsya.Api.Services;

// Synthetic development documents only. Never legal approval or processing authorization.
// Keep previously published version text immutable when introducing a new version.
public static class PrivacyConsentDraftCatalogue
{
    public sealed record Document(PrivacyConsentPurpose Purpose, string Version,
        string Sha256, string Text, bool IsDraft);

    private const string Version = "review-draft-v1";
    private const string Notice = "HUKUKİ İNCELEME TASLAĞI — yalnızca sentetik demo. "
        + "Gerçek kişisel veri işleme izni değildir. Tercih isteğe bağlıdır; temel hizmete şart değildir. "
        + "İzin verme ve geri çekme işlevi ayrı aşamada geliştirilecektir. "
        + "Veri sorumlusu, alıcılar, hukuki dayanak ve saklama süresi kurumca onaylanmamıştır.";

    private static Document Make(PrivacyConsentPurpose purpose, string body)
    {
        var text = Notice + "\nSürüm: " + Version + "\nAmaç: " + body;
        return new(purpose, Version,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant(),
            text, true);
    }

    public static IReadOnlyList<Document> Documents { get; } = Array.AsReadOnly(new[]
    {
        Make(PrivacyConsentPurpose.LocalPhotoAnalysis,
            "Yüklenen eşya fotoğrafını yerel modelle isteğe bağlı analiz etme. Analiz çıktısı hatalı olabilir."),
        Make(PrivacyConsentPurpose.MaskedPhotoPublication,
            "İlan sahibinin ayrıca onayladığı maskelenmiş eşya fotoğrafını yetkili kullanıcılara gösterme."),
        Make(PrivacyConsentPurpose.ApproximateLocationPublication,
            "İlan sahibinin ayrıca seçtiği yaklaşık eşya konumunu kampüs haritasında gösterme.")
    });

    public static bool IsEnabled(string environment, string? flag)
        => string.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase)
            && bool.TryParse(flag, out var enabled) && enabled;
}
