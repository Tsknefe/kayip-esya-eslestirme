# Kayıp Eşya Kullanıcı Portalı (prototip)

Bu istemci `apps/admin-panel/user-portal/` altında, .NET API ile yerel ortamda çalışır.

## Yerel başlatma

API sunucusunu ve kullanıcı portalını ayrı süreçlerde çalıştırın.
`py -3 -m http.server 5173 --bind 127.0.0.1 --directory apps/admin-panel`

Tarayıcı: `http://127.0.0.1:5173/user-portal/`

## Kontroller

`node --test apps/admin-panel/tests/*.test.js`

Uyarı: AI marka tahmini, maskeleme ve gizlilik ön kontrolü kesin güvenlik veya sahiplik kanıtı değildir.
İlan verisi, kullanıcı onayı ve görsel yayınlama yetkisi sunucuda ayrıca kontrol edilir.
Yerel demo ve gerçek ortam veritabanlarını karıştırmayın.
