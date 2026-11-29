using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace KayipEsya.Api.Endpoints;

public static class StudentRegistrationEndpoints
{
    private const string PrivacyVersion = "review-draft-v2";
    private const string TermsVersion = "review-draft-v2";

    // Synthetic development documents only.
    // These must never be presented as finalized legal notices.
    private const string PrivacyText =
        """
KVKK AYDINLATMA METNİ — HUKUKİ İNCELEME TASLAĞI
Sürüm: review-draft-v2

Bu metin yalnızca sentetik verilerle yürütülen geliştirme ve hukuki inceleme içindir. Gerçek kişisel verilerle üyelik veya öğrenci başvurusu alınmasına izin vermez.

1. Veri sorumlusu
[ONAY BEKLİYOR: Veri sorumlusunun gerçek adı/unvanı, varsa temsilcisi ve doğrulanmış iletişim bilgileri.] Üniversitenin veri sorumlusu olduğu varsayılmamaktadır.

2. İşlenen veriler ve toplama yöntemi
Kayıt formundan ad soyad, e-posta, öğrenci başvurularında öğrenci numarası ve uygulama parolasından üretilen parola özeti; başvuru işlemlerinden durum, işlem zamanı, yetkili inceleme kaydı ve hukuki belge teyitleri elde edilir. İlan oluşturulduğunda eşya özellikleri, açıklamalar, olay tarihi, girilen konum ve isteğe bağlı fotoğraflar işlenebilir. Sahiplik, teslim ve mesajlaşma işlemlerinde ilgili kayıtlar, mesajlar, işlem tarihleri ve bildirimler oluşabilir. Güvenlik amacıyla bağlantı ve işlem kayıtları işlenebilir. Üniversite OBS parolası veya T.C. kimlik numarası kayıt formunda talep edilmez.

3. İşleme amaçları ve hukuki sebepler
Hesap ve başvuru işlemleri: üyelik ve öğrenci başvurusunun değerlendirilmesi, kimlik ve başvuru sahipliği doğrulaması; değerlendirilmesi önerilen dayanak 6698 sayılı Kanun madde 5/2-c (sözleşme ile doğrudan ilgili ve gerekli işlemler).
İlan, eşleştirme, sahiplik ve teslim işlemleri: kullanıcının talep ettiği hizmetin yürütülmesi; önerilen dayanak madde 5/2-c.
Güvenlik, kötüye kullanım önleme ve denetim: ölçülülük ve temel haklar bakımından değerlendirilmek üzere madde 5/2-f; hukuki bir yükümlülük veya hak tesisi gerçekten söz konusu olduğunda ilgili işlem için madde 5/2-ç veya 5/2-e değerlendirilecektir.
İsteğe bağlı işlemler: cihaz konumu, görsel analiz veya diğer ek işlevler için somut işleme şartı ayrıca belirlenecek, açık rıza gereken işlemlerde ayrı ve özgür tercih sunulacaktır. Cihaz izni tek başına KVKK açık rızası değildir.
[ONAY BEKLİYOR: Her veri kategorisi ve işlem için kesin hukuki sebep ve gereklilik değerlendirmesi.]

4. Aktarım ve erişim
Başvuru ve hesap bilgilerine yalnızca görevleri için gerekli yetkiye sahip kişiler erişebilmelidir. Teslim ve sahiplik süreçlerinde ilgili katılımcılara yalnızca işlev için gerekli bilgiler sunulmalıdır. Alıcı grupları, aktarım amaçları, hukuki sebepleri, barındırma ve varsa yurt dışı aktarım mekanizmaları gerçek veri akışı üzerinden belirlenecektir. [ONAY BEKLİYOR: Alıcı ve aktarım envanteri; Kanun madde 8 ve 9 değerlendirmesi.]

5. Saklama ve imha
Kişisel veriler işleme amacı için gerekli süreyle saklanmalı, işleme şartları ortadan kalktığında mevzuata uygun biçimde silinmeli, yok edilmeli veya anonimleştirilmelidir. Başvuru sonuçlandığında başvuru tablosundaki parola özeti kaldırılır; kalan başvuru bilgileri, mesajlar, fotoğraflar, denetim kayıtları, yedekler ve arama indeksleri için ayrı süreler ve imha prosedürleri belirlenmelidir. [ONAY BEKLİYOR: Saklama süreleri ve imha takvimi.]

6. İlgili kişinin hakları ve başvuru
Kanun madde 11 kapsamında ilgili kişi kendisine ilişkin veri işlenip işlenmediğini öğrenebilir; bilgi talep edebilir; işleme amacını ve amaca uygun kullanımı öğrenebilir; yurt içi ve dışı alıcıları öğrenebilir; eksik veya yanlış bilgilerin düzeltilmesini, kanuni şartları oluştuğunda silme veya yok etmeyi ve bu işlemlerin alıcılara bildirilmesini isteyebilir; yalnızca otomatik analizden doğan aleyhe sonuca itiraz edebilir ve hukuka aykırı işleme nedeniyle uğradığı zararın giderilmesini talep edebilir.
Madde 13 uyarınca başvurular niteliğine göre en kısa sürede ve en geç otuz gün içinde sonuçlandırılır. [ONAY BEKLİYOR: Veri sorumlusuna ait doğrulanmış başvuru adresi ve kanalları.]

7. Bilgilendirme teyidi
Aydınlatma metninin okunduğuna ilişkin teyit açık rıza değildir; kanuni haklardan feragat anlamına gelmez. Açık rıza gerektiren isteğe bağlı işlemler ayrı olarak ele alınacaktır.
""";

    private const string TermsText =
        """
ÜYELİK VE KULLANIM KOŞULLARI — HUKUKİ İNCELEME TASLAĞI
Sürüm: review-draft-v2

Bu metin geliştirme ve hukuki inceleme içindir; gerçek kullanıcılarla kurulacak üyelik sözleşmesi olarak kullanılamaz. [ONAY BEKLİYOR: Hizmet sunucusunun kimliği, iletişim bilgileri ve uygulanacak nihai koşullar.]

1. Hizmetin kapsamı
Akıllı Kayıp Eşya Eşleştirme Sistemi, kayıp ve bulunan eşya bildirimlerini, olası eşleşmeleri, sahiplik taleplerini ve yetkili teslim noktalarıyla iletişimi destekler. Eşleşme önerileri tek başına sahiplik kanıtı değildir. Teslim kararı yetkili inceleme ve gerekli doğrulamaya bağlıdır.

2. Hesap ve öğrenci başvurusu
Kullanıcı doğru ve kendisine ait bilgiler vermeli, uygulama için ayrı parola kullanmalı ve hesabını korumalıdır. Öğrenci başvurusu yetkili incelemesine tabidir; başvuru gönderilmesi kabul garantisi değildir. Üniversite OBS parolası istenmez. Kimlik ve başvuru sahipliği doğrulanmadan hesap açılmamalıdır. Ret, kötüye kullanım veya yanlış bilgi nedeniyle alınan kararlar için [ONAY BEKLİYOR: itiraz ve iletişim kanalı] belirlenmelidir.

3. İlan, fotoğraf ve iletişim kuralları
Kullanıcı yalnızca hukuka uygun, doğru ve ilgili içerik yüklemeli; üçüncü kişilerin kişisel verilerini, kimlik belgelerini, özel iletişim bilgilerini, parolalarını veya izinsiz görüntülerini paylaşmamalıdır. Sahte sahiplik iddiası, dolandırıcılık, taciz, tehdit, yetkisiz erişim ve sistemi kötüye kullanma yasaktır. Teslim noktası mesajları uçtan uca şifreli olarak sunulmamaktadır; hassas bilgi paylaşılmamalıdır.

4. Eşleştirme ve teslim
Otomatik eşleşme ve görsel analiz sonuçları hatalı olabilir; sonuçlar doğrulanmadan mülkiyet veya kimlik hakkında kesin karar verilmemelidir. Eşya tesliminde ilgili teslim prosedürü uygulanır. Hizmetin sınırları kullanıcıya açıklanır; emredici hukuk hükümlerinden doğan sorumluluk ve kullanıcı hakları bu koşullarla ortadan kaldırılamaz.

5. Moderasyon ve güvenlik
Kötüye kullanım şüphesi bulunan ilan ve işlemler yetki ve ölçülülük çerçevesinde incelenebilir. Gerektiğinde erişim sınırlandırılabilir; karar, gerekçe ve itiraz süreçleri nihai işletim politikasında tanımlanmalıdır. Kullanıcılar sistemdeki güvenlik açıklarını istismar etmemeli, yetkisiz kişisel veri toplamamalıdır.

6. Kişisel veriler ve üyelik kabulü
Kişisel veri işleme faaliyetleri ayrı KVKK aydınlatma metninde açıklanır. Bu koşulların kabulü genel açık rıza olarak değerlendirilemez. İsteğe bağlı ve açık rıza gerektiren işlemlere rıza vermemek, temel hizmetin sunulması için gerekli olmayan hallerde üyeliği engellememelidir.

7. Değişiklik, hesap kapatma ve başvuru
Koşullar sürümlü tutulmalı, önemli değişiklikler kullanıcıya bildirilmeli ve gerektiğinde yeni kabul alınmalıdır. Hesap kapatma, kişisel veri talepleri, itiraz ve şikayet kanalları nihai hizmet sunucusu tarafından açıklanmalıdır. Kanuni haklar saklıdır.
""";

    private static readonly string PrivacyHash = Hash(PrivacyText);
    private static readonly string TermsHash = Hash(TermsText);

    private static string Hash(string text) =>
        Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(text))
        ).ToLowerInvariant();

    public sealed record StudentRegistrationRequest(
        string? StudentNumber,
        string? Email,
        string? DisplayName,
        string? Password,
        bool PrivacyAcknowledged,
        bool TermsAccepted,
        string? PrivacyNoticeVersion,
        string? PrivacyNoticeSha256,
        string? TermsVersion,
        string? TermsSha256);

    public static RouteGroupBuilder MapStudentRegistrationEndpoints(
        this RouteGroupBuilder auth)
    {
        auth.MapGet(
            "/student-registration-documents",
            Documents);

        auth.MapGet("/registration-documents", Documents);

        auth.MapPost(
            "/student-register",
            RegisterStudentAsync)
            .WithMetadata(
                new AuthAbuseProtection.IpQuotaMarker(
                    AuthAbuseProtection.IpQuota.Register));

        return auth;
    }

    internal static bool DraftRegistrationEnabled(
        IWebHostEnvironment environment,
        IConfiguration configuration)
        => environment.IsDevelopment() &&
           configuration.GetValue<bool>(
               "StudentApplications:EnableDraftRegistration");

    internal static bool HasCurrentDraftDocuments(
        StudentApplication application)
        => application.PrivacyNoticeVersion == PrivacyVersion &&
           application.PrivacyNoticeSha256 == PrivacyHash &&
           application.TermsVersion == TermsVersion &&
           application.TermsSha256 == TermsHash;

    internal static IResult? ValidateLegalEvidence(
        bool privacyAcknowledged, bool termsAccepted,
        string? privacyVersion, string? privacyHash,
        string? termsVersion, string? termsHash)
    {
        if (!privacyAcknowledged || !termsAccepted)
            return Results.BadRequest(new { message = "Zorunlu bilgilendirme ve uyelik kosullari teyit edilmelidir." });
        if (privacyVersion != PrivacyVersion || privacyHash != PrivacyHash ||
            termsVersion != TermsVersion || termsHash != TermsHash)
            return Results.Conflict(new { message = "Belge surumleri guncel degil. Belgeleri yeniden inceleyin." });
        return null;
    }

    internal static RegistrationLegalAcceptance CreateAcceptance(Guid userId, DateTime now) => new()
    {
        UserId = userId,
        PrivacyNoticeVersion = PrivacyVersion,
        PrivacyNoticeSha256 = PrivacyHash,
        TermsVersion = TermsVersion,
        TermsSha256 = TermsHash,
        PrivacyAcknowledgedAtUtc = now,
        TermsAcceptedAtUtc = now,
        RecordedAtUtc = now
    };

    private static IResult Documents(
        IWebHostEnvironment environment,
        IConfiguration configuration,
        HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";

        if (!DraftRegistrationEnabled(environment, configuration))
            return Results.StatusCode(
                StatusCodes.Status503ServiceUnavailable);

        return Results.Ok(new
        {
            isDraft = true,
            privacyNotice = new
            {
                version = PrivacyVersion,
                sha256 = PrivacyHash,
                text = PrivacyText
            },
            terms = new
            {
                version = TermsVersion,
                sha256 = TermsHash,
                text = TermsText
            }
        });
    }

    private static IResult ApplicationReceived() =>
        Results.Json(new
        {
            message = "Basvuru isteginiz alindi. Hesap erisimi icin yetkili onayi gerekir."
        }, statusCode: StatusCodes.Status202Accepted);

    private static async Task<IResult> RegisterStudentAsync(
        StudentRegistrationRequest request,
        AppDbContext db,
        IPasswordHasher<AppUser> hasher,
        IWebHostEnvironment environment,
        IConfiguration configuration,
        CancellationToken ct)
    {
        if (!DraftRegistrationEnabled(environment, configuration))
            return Results.StatusCode(
                StatusCodes.Status503ServiceUnavailable);

        if (ValidateLegalEvidence(request.PrivacyAcknowledged, request.TermsAccepted,
            request.PrivacyNoticeVersion, request.PrivacyNoticeSha256,
            request.TermsVersion, request.TermsSha256) is { } evidenceError)
            return evidenceError;

        string number =
            (request.StudentNumber ?? "").Trim();

        string email =
            (request.Email ?? "").Trim().ToLowerInvariant();

        string name =
            (request.DisplayName ?? "").Trim();

        if (number.Length is < 1 or > 32 ||
            number.Any(c => c is < '0' or > '9'))
            return Results.BadRequest(new
            {
                message = "Gecersiz ogrenci numarasi."
            });

        if (email.Length > 254 ||
            !MailAddress.TryCreate(email, out var parsed) ||
            parsed.Address != email)
            return Results.BadRequest(new
            {
                message = "Gecersiz e-posta."
            });

        if (name.Length is < 2 or > 80 ||
            request.Password is null ||
            request.Password.Length is < 8 or > 128)
            return Results.BadRequest(new
            {
                message = "Ad 2-80, sifre 8-128 karakter olmali."
            });

        var now = DateTime.UtcNow;

        var application = new StudentApplication
        {
            StudentNumber = number,
            Email = email,
            DisplayName = name,
            Status = StudentApplicationStatus.Pending,
            PrivacyNoticeVersion = PrivacyVersion,
            PrivacyNoticeSha256 = PrivacyHash,
            TermsVersion = TermsVersion,
            TermsSha256 = TermsHash,
            PrivacyAcknowledgedAtUtc = now,
            TermsAcceptedAtUtc = now,
            CreatedAtUtc = now
        };

        // Hash against the future account identity.
        // Approval must preserve this ID when creating the account.
        var candidate = new AppUser
        {
            Id = application.Id,
            Email = email,
            StudentNumber = number,
            DisplayName = name,
            Role = UserRole.User
        };

        application.PasswordHash =
            hasher.HashPassword(candidate, request.Password);

        // Keep the public response neutral for duplicate identifiers.
        // Do not overwrite an existing account or pending application.
        if (await db.Users.AsNoTracking().AnyAsync(
            u => u.Email == email ||
                 u.StudentNumber == number, ct))
            return ApplicationReceived();

        if (await db.StudentApplications.AsNoTracking().AnyAsync(
            a => a.Status == StudentApplicationStatus.Pending &&
                 (a.Email == email ||
                  a.StudentNumber == number), ct))
            return ApplicationReceived();

        db.StudentApplications.Add(application);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                ConstraintName:
                    "IX_StudentApplications_Email" or
                    "IX_StudentApplications_StudentNumber"
            } ||
            (ex.InnerException is SqliteException
                { SqliteExtendedErrorCode: 2067 } sqlite &&
                (sqlite.Message.Contains(
                    "StudentApplications.Email") ||
                 sqlite.Message.Contains(
                    "StudentApplications.StudentNumber"))))
        {
            return ApplicationReceived();
        }

        return ApplicationReceived();
    }
}