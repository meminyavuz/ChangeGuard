# ChangeGuard Proje Planı

Kurumsal sistemlerde bir değişiklik yapılmadan önce neleri etkileyeceğini, ne kadar riskli olduğunu ve kimin onaylaması gerektiğini gösterir.

## Servisler

| # | Servis | Cevapladığı soru | Durum |
|---|---|---|---|
| 1 | Identity | Bu kişi kim, yetkisi ne? | Temeli hazır |
| 2 | Katalog | Hangi sistemler ve veriler var, kim kime bağlı? | İlk sürümü hazır |
| 3 | Değişiklik Talebi | Kim, neyi, neden değiştirmek istiyor? | İlk sürümü hazır |
| 4 | Etki Analizi | Bu değişiklik neleri etkiler, ne kadar riskli? | Sırada |
| 5 | Onay | Kim onaylamalı, onayladı mı? | |
| 6 | Bildirim | Etkilenen ekiplere kim haber verecek? | |
| 7 | Denetim Kaydı | Kim, ne zaman, ne yaptı? | |
| 8 | API Gateway | Dışarıdan gelen istek hangi servise gidecek? | |

Sıra bağımlılığa göredir: her servis öncekilerin bilgisini kullanır. İlk 4 servis bitince projenin ana fikri çalışır.

## Katalog, ilk sürüm

- **Varlık:** ad, tür (servis, veritabanı, tablo, rapor), sorumlu ekip.
- **Bağımlılık:** "A, B'yi kullanıyor" bilgisi. Yalnızca doğrudan bağımlılık sorgulanır; zincirleme etki Etki Analizi servisinin işidir.
- **Yetki:** Giriş yapan herkes görür, yalnızca `Admin` ekler ve değiştirir. Identity'nin token'ı açık anahtarla doğrulanır.

Adımlar (her birinin tasarımı ayrıca onaylanır):

- 12: Boş Katalog servisi, kendi veritabanı ve health check
- 13: Token doğrulama
- 14: Varlık ekleme ve listeleme
- 15: Bağımlılık ekleme ve sorgulama

## Değişiklik Talebi, ilk sürüm

- **Talep:** başlık, neden, sahibi, aşama ve değişecek bir veya daha fazla varlık.
- **Aşamalar:** Taslak, Gönderildi, İptal. Taslağı yalnızca sahibi düzenler. Göndermek için en az bir varlık gerekir. Gönderilen talep kilitlenir. İptali yalnızca sahibi yapar, geri dönüşü yoktur. Onaylama ve reddetme Onay servisiyle birlikte eklenir.
- **Yetki:** Giriş yapan herkes talep açar. Taslağı yalnızca sahibi, gönderilmiş talepleri giriş yapan herkes görür.
- **Katalog bağı:** Varlığın var olduğu, eklenirken Katalog API'sine sorularak doğrulanır.

Adımlar (her birinin tasarımı ayrıca onaylanır):

- 16: Boş servis, kendi veritabanı, health check ve token doğrulama
- 17: Taslak açma, düzenleme ve listeleme
- 18: Taslağa varlık ekleme
- 19: Gönderme ve iptal
