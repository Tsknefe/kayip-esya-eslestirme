# Adım 34.6 - Teslim Noktası Denetim ve Veritabanı Güvenliği

## Kapsam

Teslim noktalarının yönetimine ilişkin altı denetim işlemi uygulanmıştır:

1. Created
2. Approved
3. Deactivated
4. StaffAssigned
5. StaffRevoked
6. StaffReactivated

Kayıtlar PickupLocationAuditLogs tablosunda tutulmaktadır.
ActorId işlemi gerçekleştiren yöneticiyi, TargetUserId ise
ilgili görevliyi belirtmektedir. Zaman bilgisi UTC olarak kaydedilir.

## Transaction bütünlüğü

İşlem ve denetim kaydı birlikte başarılı olmalı veya birlikte
geri alınmalıdır. Denetim kaydı yazılamadığında asıl yönetim
işleminin kalıcı olmaması hedeflenmiştir.

SQLite ve PostgreSQL üzerinde zorunlu denetim hatalarıyla
rollback senaryoları test edilmiştir.

PostgreSQL üzerinde eşzamanlı yönetici istekleri üç tur
çalıştırılmıştır. İncelenen yarış senaryolarında yalnızca bir
işlem başarılı olmuş ve mükerrer denetim kaydı oluşmamıştır.

Bu testler bütün olası yarış koşullarını kapsamaz.

## Yerel doğrulama sonuçları

- .NET birim testleri: 230/230 başarılı.
- SQLite atomik iptal ve yetki iptali: 47 kontrol.
- SQLite görevli atama ve yeniden etkinleştirme: 50 kontrol.
- PostgreSQL temel HTTP ve rollback: 59 kontrol.
- PostgreSQL eşzamanlılık: 116 kontrol.
- PostgreSQL sınırlı rol yetkileri: 19 kontrol.
- PostgreSQL sınırlı rol ile gerçek API: 45 kontrol.

Bu testler izole geliştirme ortamlarında yapılmıştır.
Üretim veritabanlarına migration uygulanmamıştır.

## PostgreSQL yetki ayrımı

Önerilen dağıtım mimarisi iki ayrı veritabanı hesabı kullanır:

- Migration hesabı: şema güncelleme ve bakım yetkileri.
- Runtime API hesabı: yalnızca uygulama için gerekli veri yetkileri.

Runtime hesabı veritabanı sahibi veya SUPERUSER olmamalıdır.
Migration hesabının kimlik bilgileri API ortamına verilmemelidir.

Mevcut şema ve yetkiler yetkili yönetici tarafından
incelendikten sonra runtime hesabına denetim tablosunda
yalnızca SELECT ve INSERT izni verilmelidir.

Örnek SQL (rol adı ortama göre uyarlanmalıdır):

```sql
GRANT SELECT, INSERT
ON TABLE public."PickupLocationAuditLogs"
TO ke_audit_app;

REVOKE UPDATE, DELETE, TRUNCATE
ON TABLE public."PickupLocationAuditLogs"
FROM ke_audit_app;

REVOKE INSERT, UPDATE, DELETE, TRUNCATE
ON TABLE public."__EFMigrationsHistory"
FROM ke_audit_app;
```

Diğer tabloların erişim yetkileri ayrıca değerlendirilmelidir.
Test sırasında kullanılan geniş tablo izinleri üretim için
nihai en az yetki politikası olarak kabul edilmemelidir.

PUBLIC ve üyelik yoluyla miras alınan yetkiler dahil etkin
izinler has_table_privilege ile doğrulanmalıdır.

API yapılandırmasında:

- Database__Provider=Postgres
- Database__ApplyPostgresMigrationsOnStartup=false
- ConnectionStrings__Postgres=runtime hesabının bağlantısı

Migration'lar ayrı, kontrollü dağıtım aşamasında uygulanmalıdır.
Bağlantı parolaları kaynak kodda veya Git deposunda tutulmamalıdır.

## Sınırlar ve kalan güvenlik işleri

- Veritabanı sahibi ve superuser yetkileri bu rol kısıtlarını aşabilir.
- Yetkili veritabanı yöneticisine karşı kriptografik değişmezlik yoktur.
- Denetim kayıtlarının saklama ve arşivleme politikası tanımlanmalıdır.
- Erişim günlükleri, yetki gözden geçirmeleri ve yedekleme gerekir.
- Üretim dağıtımında rol yetkileri tekrar doğrulanmalıdır.
- Kullanıcı arayüzündeki harita ve teslim süreçleri ayrı iş paketidir.

Bu belge üretim veritabanında herhangi bir yetki değişikliği
gerçekleştirildiği anlamına gelmez.