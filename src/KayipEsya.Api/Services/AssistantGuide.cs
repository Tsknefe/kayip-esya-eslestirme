using System.Globalization;

namespace KayipEsya.Api.Services;

public sealed record AssistantReply(
    string Intent,
    string Reply,
    string SpokenText,
    string[] SuggestedActions);

/// <summary>
/// Deterministic Turkish help assistant. No third-party AI, personal record
/// descriptions, secrets or sensitive user data are transmitted.
/// SpokenText can be read aloud by the web/mobile client's TTS engine.
/// </summary>
public static class AssistantGuide
{
    public static AssistantReply Respond(string message, int ownReports)
    {
        string text = message.Trim().ToLower(new CultureInfo("tr-TR"));
        if (text.Contains("kaç bildirim", StringComparison.Ordinal) ||
            text.Contains("bildirimlerim", StringComparison.Ordinal) ||
            text.Contains("kayıtlarım", StringComparison.Ordinal))
        {
            string reply = $"Şu anda {ownReports} eşya bildirimin bulunuyor. Bildirimlerini görüntülemek için 'Bildirimlerim' bölümünü açabilirsin.";
            return new("my_reports", reply, reply, ["/api/v1/reports/mine"]);
        }

        if (text.Contains("kaybet", StringComparison.Ordinal) ||
            text.Contains("kayıp", StringComparison.Ordinal) ||
            text.Contains("bulamıyorum", StringComparison.Ordinal))
        {
            const string reply = "Kaybettiğin eşyanın kategorisini, rengini, ayırt edici özelliklerini, son gördüğün yeri ve zamanı belirt. İstersen fotoğraf ekleyebilirsin. Sistem eşleşme önerileri gösterebilir; bu öneriler sahiplik kanıtı değildir.";
            return new("lost_report", reply, reply,
                ["/api/v1/reports", "/api/v1/reports/mine"]);
        }

        if (text.Contains("buldum", StringComparison.Ordinal) ||
            text.Contains("bulunan", StringComparison.Ordinal) ||
            text.Contains("teslim", StringComparison.Ordinal))
        {
            const string reply = "Bulduğun eşyayı açıklamasıyla bildir. Sahiplik talebini ancak uygun doğrulama yapıldıktan sonra onayla. Değerli eşya veya kimlik gibi belgeler için kurumun güvenlik birimine başvur.";
            return new("found_or_delivery", reply, reply,
                ["/api/v1/reports", "/api/v1/claims/received"]);
        }

        if (text.Contains("fotoğraf", StringComparison.Ordinal) ||
            text.Contains("kamera", StringComparison.Ordinal) ||
            text.Contains("resim", StringComparison.Ordinal))
        {
            const string reply = "Eşya bildiriminin fotoğrafını kamera veya galeriden seçerek yükleyebilirsin. Kişisel belge, adres veya kimlik numarası görünmediğinden emin ol. Fotoğraflar yalnızca yetkili erişimle sunulur.";
            return new("photo_help", reply, reply, ["/api/v1/reports/mine"]);
        }

        if (text.Contains("eşleş", StringComparison.Ordinal) ||
            text.Contains("benzer", StringComparison.Ordinal))
        {
            const string reply = "Bildirimindeki kategori, başlık, renk, marka, konum ve zamanı kullanarak olası eşleşmeleri kontrol edebilirsin. Yüksek eşleşme puanı otomatik sahiplik onayı anlamına gelmez.";
            return new("matching_help", reply, reply,
                ["/api/v1/reports/mine"]);
        }

        const string defaultReply = "Kayıp eşya bildirimi oluşturma, bulunan eşyayı bildirme, eşleşmeleri kontrol etme, fotoğraf yükleme ve güvenli teslim konusunda yardımcı olabilirim. Ne yapmak istiyorsun?";
        return new("help", defaultReply, defaultReply,
            ["/api/v1/reports/mine"]);
    }
}
