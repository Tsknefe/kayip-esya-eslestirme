# Kayıp Eşya Sistemi — Admin Paneli Frontend Entegrasyonu

**Backend:** Adım 28.5 · **Dal:** `feature/ownership-verification`  
**Durum:** API sözleşmesi ve TypeScript istemcisi hazır; **panelin görsel arayüzü henüz geliştirilmedi**.

## 1. Oturum ve gerçek yetkiler

Normal giriş endpoint'i `POST /api/v1/auth/token` üzerinden JWT alınır.
Panel, ilk açılışta `GET /api/v1/admin/me` endpoint'ini
`Authorization: Bearer <token>` başlığıyla çağırır.

- `200`: en az Staff yetkisi vardır; gerçek rol ve ekran yetkileri döner.
- `401`: geçersiz/eksik oturum; tekrar giriş ekranı göster.
- `403`: hesapta admin paneli yetkisi yok; yönetici sayfalarını kapat.

Örnek (temsili) yanıt:

~~~json
{
  "id": "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
  "displayName": "Örnek Görevli",
  "role": "Moderator",
  "bootstrapAdministrator": false,
  "capabilities": {
    "canViewDashboard": true,
    "canViewReports": true,
    "canViewClaims": true,
    "canViewUsers": true,
    "canReviewModeration": true,
    "canHideReports": true,
    "canRestoreReports": false,
    "canViewAudit": false,
    "canManageRoles": false
  }
}
~~~

`role` veritabanında saklanan roldür; `bootstrapAdministrator` sunucudaki
açık izin listesinden ayrı hesaplanır. Capability işaretleri **yalnızca UI
görünümü** içindir; backend her istekte güncel veritabanı rolünü kontrol eder.
JWT'nin içinden rol türetip güvenlik kararı almayın.

## 2. Ekran/API haritası

Aşağıdaki yolların tamamı `/api/v1` ön ekiyle çağrılır.

| Önerilen ekran | Endpoint | Yetki |
| --- | --- | --- |
| Dashboard | `GET /admin/me` ve `GET /admin/summary` | Staff |
| Eşya listesi | `GET /admin/reports?status=Active&isHidden=false&offset=0&limit=20` | Staff |
| Sahiplik talepleri | `GET /admin/claims?status=Pending` | Staff |
| Kullanıcılar | `GET /admin/users` | Moderator |
| Şikâyet kuyruğu | `GET /admin/moderation?status=Pending` | Moderator |
| Şikâyet detayları | `GET /admin/moderation/{id}` | Moderator |
| Karar oluşturma | `PUT /admin/moderation/{id}/decision` | Moderator |
| İlan gizleme | `PUT /admin/reports/{id}/visibility` | Moderator |
| İlan geri açma | Aynı endpoint | Administrator |
| Yetki geçmişi | `GET /admin/audit` | Administrator |
| İlan görünürlük geçmişi | `GET /admin/visibility-audit` | Administrator |
| Rol atama | `PUT /admin/users/{id}/role` | **Sadece** başlangıç (bootstrap) yöneticisi |

Kullanıcı listesi özel e-posta/parola bilgisi döndürmez; ilan listesi
özel fotoğraf veya eşya açıklaması döndürmez. Listeler **dizi**
döndürür, `totalCount` veya `nextCursor` alanı içermez.
Sayfalama: `offset` 0-10000, `limit` 1-100.

## 3. Güvenli moderasyon ve geri alma

1. Moderatör `Pending` kuyruğunu ve raporun genel bilgilerini görür.
2. Şikâyet ayrıntılarını inceler; kendi şikâyetini veya ilişkili olduğu
   ilanı/claim'i inceleyemez.
3. En az 10 en fazla 500 karakterlik notla `Dismissed` veya `Escalated`
   kararı verir.
4. `Escalated` duruma geçmiş ve hedefi `Report` olan şikâyete bağlı
   ilan, bağımsız bir moderatör tarafından gerekçeyle gizlenebilir.
5. Gizli ilan arama ve eşleştirmeye katılmaz; sahibi kendi hesabında görür.
6. Yalnızca Administrator veya bootstrap yönetici, gerekçeyle geri açabilir.
7. `409` durumunda eski sonucu tekrar göndermek yerine ilgili sayfayı yenile.

Şikâyet sonucu eşyanın sahibi değişmez; teslim işlemi yapılmaz. Başkasının
özel fotoğrafını yöneticilere açan bir endpoint mevcut değildir.

## 4. Framework bağımsız TypeScript istemcisi

Frontend ekibi `admin-api.ts` dosyasını web projesine alabilir:

~~~ts
import { createAdminApi, AdminApiError } from "./admin-api";

// sessionAccessToken: mevcut login akışından, bellekte tutulan token.
// 5080 örnektir; gerçek API portunu uygulama ayarından alın.
const api = createAdminApi("http://127.0.0.1:5080", () => sessionAccessToken);

async function loadPanel() {
  try {
    const [session, summary] = await Promise.all([api.me(), api.summary()]);
    const hiddenReports = await api.reports({ isHidden: true, limit: 20 });
    return { session, summary, hiddenReports };
  } catch (error) {
    if (error instanceof AdminApiError && error.status === 403) {
      // Yetkisiz sayfasına yönlendir, admin ekranını kapat.
    }
    throw error;
  }
}
~~~

Bu kod bir **API istemcisi örneğidir**, çalışır durumda görsel panel değildir.
Token'ı `localStorage`, query parametresi, konsol logu veya GitHub'a koymayın.
Uygulamada HTTPS, oturum yenileme ve mümkünse HttpOnly cookie/BFF
mimarisi ayrıca değerlendirilmelidir.

## 5. Ayrı porttaki frontend için CORS

Backend hiçbir frontend origin'ini otomatik yetkilendirmez.
Örneğin Vite `http://localhost:5173` üzerinden çalışıyorsa API başlatılan
PowerShell'de şu ayarı yapın:

~~~powershell
$env:Cors__AllowedOrigins__0 = "http://localhost:5173"
~~~

API'yi yeniden başlatın. Sadece belirtilen HTTP(S) **origin**'lere
`Access-Control-Allow-Origin` eklenir; yıldız, yol, kullanıcı bilgisi ve
rastgele adresler kabul edilmez. İstemci `Authorization: Bearer` kullanır;
cross-origin cookie/`AllowCredentials` etkin değildir.

Native mobil uygulamalar tarayıcı CORS kısıtına tabi değildir. CORS bir
kimlik doğrulama veya güvenlik duvarı mekanizması değildir.

## 6. Ekran kabul kriterleri

- Kullanıcı rolü `/admin/me` üzerinden alınır; rol değişince yeniden sorgulanır.
- Panel yetkisi yoksa gizli içerik/yetkili eylemler ekranda gösterilmez.
- `401` tekrar giriş; `403` erişim reddi; `409` yeniden yükleme;
  `429` hız sınırı; `500` genel hata ekranı.
- Gizleme, geri açma, moderasyon kararı ve rol değişikliğinde ayrı onay
  diyaloğu ve zorunlu gerekçe gösterilir.
- Görsel tasarım ve browser E2E ekran testleri frontend ekibinin sonraki işleridir.
- Kurum bazlı yetki ayrımı, 2FA, oturum yenileme ve production deployment
  tamamlanmadığından gerçek kullanıcılarla canlı pilot yapılmamalıdır.

## 7. Backend testleri

~~~powershell
cd C:\Users\TR\Desktop\kayip-esya-eslestirme
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-ApiE2E.ps1 -RepoRoot (Get-Location).Path
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\e2e\Run-AdminRolesE2E.ps1 -RepoRoot (Get-Location).Path
~~~

Bu testler geçici SQLite veritabanında çalışır. Mevcut PostgreSQL
migration'ları veya kişisel fotoğraflar etkilenmez.
