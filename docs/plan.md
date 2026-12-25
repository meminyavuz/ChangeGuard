# ChangeGuard Proje Planı

Kurumsal sistemlerde bir değişiklik yapılmadan önce neleri etkileyeceğini, ne kadar riskli olduğunu ve kimin onaylaması gerektiğini gösterir.

## Servisler

| # | Servis | Cevapladığı soru | Durum |
|---|---|---|---|
| 1 | Identity | Bu kişi kim, yetkisi ne? | Temeli hazır |
| 2 | Katalog | Hangi sistemler ve veriler var, kim kime bağlı? | İlk sürümü hazır |
| 3 | Değişiklik Talebi | Kim, neyi, neden değiştirmek istiyor? | İlk sürümü hazır |
| 4 | Etki Analizi | Bu değişiklik neleri etkiler, ne kadar riskli? | İlk sürümü hazır |
| 5 | Onay | Kim onaylamalı, onayladı mı? | İlk sürümü hazır |
| 6 | Bildirim | Etkilenen ekiplere kim haber verecek? | İlk sürümü hazır |
| 7 | Denetim Kaydı | Kim, ne zaman, ne yaptı? | İlk sürümü hazır |
| 8 | API Gateway | Dışarıdan gelen istek hangi servise gidecek? | İlk sürümü hazır |

Sıra bağımlılığa göredir: her servis öncekilerin bilgisini kullanır. İlk 4 servis bitince projenin ana fikri çalışır.

## Katalog, ilk sürüm

- **Varlık:** ad, tür (servis, veritabanı, tablo, rapor; Adım 43 ile kuyruk, dış API, uygulama, dosya; Adım 53 ile view), sorumlu ekip.
- **Bağımlılık:** "A, B'yi kullanıyor" bilgisi. Yalnızca doğrudan bağımlılık sorgulanır; zincirleme etki Etki Analizi servisinin işidir.
- **Yetki:** Giriş yapan herkes görür, yalnızca `Admin` ekler ve değiştirir. Identity'nin token'ı açık anahtarla doğrulanır.

Adımlar (her birinin tasarımı ayrıca onaylanır):

- 12: Boş Katalog servisi, kendi veritabanı ve health check
- 13: Token doğrulama
- 14: Varlık ekleme ve listeleme
- 15: Bağımlılık ekleme ve sorgulama

## Değişiklik Talebi, ilk sürüm

- **Talep:** başlık, neden, sahibi, aşama ve değişecek bir veya daha fazla varlık.
- **Aşamalar:** Taslak, Gönderildi, İptal. Taslağı yalnızca sahibi düzenler. Göndermek için en az bir varlık gerekir. Gönderilen talep kilitlenir. İptali yalnızca sahibi yapar, geri dönüşü yoktur. Onaylama ve reddetme sonucu Onay servisinde tutulur.
- **Yetki:** Giriş yapan herkes talep açar. Taslağı yalnızca sahibi, gönderilmiş talepleri giriş yapan herkes görür.
- **Katalog bağı:** Varlığın var olduğu, eklenirken Katalog API'sine sorularak doğrulanır.

Adımlar (her birinin tasarımı ayrıca onaylanır):

- 16: Boş servis, kendi veritabanı, health check ve token doğrulama
- 17: Taslak açma, düzenleme ve listeleme
- 18: Taslağa varlık ekleme
- 19: Gönderme ve iptal

## Etki Analizi, ilk sürüm

- **Soru:** `GET /api/change-requests/{id}/impact`. Talepteki varlıkları doğrudan veya dolaylı kullanan bütün varlıkları, kaçıncı katta olduklarını ve risk seviyesini döner.
- **Zincir:** Servis, Katalog'a kat kat "bunları kim kullanıyor?" diye toplu sorar. Her varlığa bir kez bakar, döngüler sorun olmaz.
- **Risk (ilk sürüm, Adım 56 ile puana dönüştü):** Etkilenen yoksa Düşük. En fazla 5 varlık ve hepsi tek ekipteyse Orta. 5'ten fazla varlık veya birden fazla ekip varsa Yüksek. Seçilen bir varlık Katalog'dan silinmişse ve sonuç zaten Yüksek değilse Belirsiz.
- **Sonuç saklanmaz**, her istekte hesaplanır; servisin veritabanı yoktur. Onaylayanın gördüğü sonucu saklamak Onay servisinde konuşulacak.
- **Yetki:** Sorular kullanıcının token'ıyla sorulur; talebi göremeyen analizini de göremez. Bir servis cevap vermezse eksik sonuç yerine 503 döner.

Adımlar (her birinin tasarımı ayrıca onaylanır):

- 20: Token doğrulamayı ortak kitaplığa taşıma
- 21: Katalog'a toplu "kim kullanıyor?" sorgusu
- 22: Etki Analizi servisinin iskeleti
- 23: Zinciri takip etme ve risk hesabı

## Onay, ilk sürüm

- **Başlatma:** Gönderilmiş talep için onayı talebin sahibi veya bir `Approver` başlatır. O anki risk ve etkilenen varlıklar kaydedilir, herkes aynı sonuca göre karar verir.
- **Gereken onay:** Low ve Medium için 1, High ve Unknown için 2 farklı kişi. Tek ret talebi reddeder, gerekçe zorunludur.
- **Yetki:** Yalnızca `Approver` karar verir, bir kişi bir kez. Kimse kendi talebine karar veremez. Admin otomatik `Approver` olmaz.
- **Geçerlilik:** Karar anında talebin hâlâ Gönderildi aşamasında olduğu kontrol edilir. Kesinleşen sonuç değişmez.
- **Kararın yeri:** Yalnızca Onay servisi. Talep Gönderildi olarak kalır. Onay başlayınca ve sonuçlanınca kuyruğa olay bırakılır.

Adımlar (her birinin tasarımı ayrıca onaylanır):

- 24: Identity'ye `Approver` rolü
- 25: Onay servisinin iskeleti ve veritabanı
- 26: Onay başlatma, risk ve etkilenenleri kaydetme
- 27: Onaylama ve reddetme

## Bildirim, ilk sürüm

- **Olaylar:** Servisler olayları RabbitMQ'ya bırakır, isteyen servis dinler. Olay önce asıl değişiklikle aynı veritabanı işleminde kaydedilir (outbox), sonra kuyruğa gönderilir; kuyruk kapalıyken de kaybolmaz.
- **Kanal:** Uygulama içi liste. Kullanıcı kendi bildirimlerini okur ve okundu diye işaretler. E-posta sonra eklenebilir.
- **Alıcılar:** Kullanıcı takip edeceği ekipleri kendisi seçer. Onay başlayınca ve sonuçlanınca etkilenen ekipleri takip edenler, sonuçlanınca ayrıca talebin sahibi haber alır.

Adımlar:

- 28: RabbitMQ ve Onay servisinin olayları
- 29: Bildirim servisinin iskeleti ve veritabanı
- 30: Ekip takip etme
- 31: Olayları dinleme, bildirim listesi ve okundu işareti

## Denetim Kaydı, ilk sürüm

- **Kaydedilenler:** Talep gönderme ve iptal, onay başlatma ve kararlar, varlık ve bağımlılık değişiklikleri, rol verme ve alma. Her kayıtta kim, ne zaman, ne yaptı bilgisi vardır. Hiç gönderilmemiş taslağın iptali kaydedilmez, çünkü taslağı yalnızca sahibi görebilir.
- **Kaynak:** Servislerin RabbitMQ'ya bıraktığı olaylar. Denetim servisi hepsini dinler ve olduğu gibi saklar.
- **Yetki:** Yalnızca `Admin` okur. Kayıt değiştiren veya silen endpoint yoktur.

Adımlar:

- 32: Identity, Katalog, Değişiklik Talebi ve Onay servislerinin eksik olayları
- 33: Denetim servisi: olayları saklama ve sorgulama

## API Gateway, ilk sürüm

- **Tek adres:** Dışarıdan gelen istekler gateway'e gelir, o da yola göre doğru servise iletir. Yönlendirme YARP ile yapılır.
- **Token kontrolü:** Kayıt, giriş ve `/health` dışında her istek geçerli token ister. Servisler token'ı kendileri de kontrol etmeye devam eder.
- **İstek sınırı:** Kayıt ve girişte IP başına dakikada 20, bütün isteklerde kullanıcı başına (token yoksa IP başına) dakikada 300. Aşınca 429 döner.

Adımlar:

- 34: Yönlendirme ve token kontrolü
- 35: İstek sınırı

## Güvenlik sıkılaştırma

- 36: Servis başına veritabanı kullanıcısı. Servis yalnızca kendi veritabanına erişir, Denetim servisi kayıtları değiştiremez ve silemez.
- 37: E-posta doğrulaması. Hesap, e-postayla gelen kod ve seçilen şifreyle oluşur; kayıt cevabı adresin kayıtlı olup olmadığını belli etmez.
- 40: Şifre sıfırlama. Unutulan şifre, e-postayla gelen tek kullanımlık kodla değiştirilir; cevap adresin kayıtlı olup olmadığını belli etmez.

## Tek komutla çalıştırma

- 38: Bütün servisler Docker'da birlikte açılır, dışarıya yalnızca gateway görünür. CI her değişiklikte imajın derlendiğini kontrol eder.

## İzleme

- **Amaç:** Bir isteğin gateway, servisler, veritabanı ve kuyruk arasındaki yolu tek ekranda görünür.
- **Araç:** Servisler OpenTelemetry standardıyla iz ve log gönderir, yerelde Aspire Dashboard gösterir. Araç değişirse servis kodu değişmez.

Adımlar:

- 39: Ortak izleme kitaplığı, izin olaylarla taşınması ve izleme ekranı

## Otomatik katalog

Amaç, bağlantıların elle girilmemesi: her ekip kendi reposundaki `changeguard.json` dosyasına neyi kullandığını yazar, CI bunu kataloğa gönderir. CI, yayından önce onay durumunu da sorabilir.

- **Kimlik:** CI gizli anahtarla kısa ömürlü token alır. GitHub'ın kendi kimliği (OIDC) sonra eklenebilir.
- **Yetki:** Makineye açıkça izin verilmeyen her şey yasaktır. Her makine yalnızca kendi servisini değiştirir, elle girilen bağlantılara dokunmaz.
- **Eksik sistemler:** Dosyada katalogda olmayan bir sistem varsa bilinenler kaydedilir, eksikler uyarı olarak döner.

Adımlar:

- 41: Makine hesapları ve token
- 42: Makine izinleri ve onay durumunu okuma
- 43: Katalog eşitleme, onun izni ve yeni varlık türleri (kuyruk, dış API, uygulama, dosya)
- 44: `changeguard.json` biçimi, gönderen ve onayı kontrol eden betik, örnek CI adımı

## Mesajlaşma yetkileri

- 45: Servis başına RabbitMQ kullanıcısı. Servis yalnızca kendi olaylarını gönderir ve kendi kuyruğunu okur.

## Web arayüzü

Projeyi API araçları olmadan, tarayıcıdan kullanmak için. React ve TypeScript ile yazılır, gateway ile aynı adresten sunulur.

Adımlar:

- 46: İskelet, giriş, talep listesi, Docker ve CI
- 47: Talep oluşturma, etki zinciri ve risk, onaylama ve reddetme
- 48: Kayıt ve şifre yenileme ekranları
- 49: Menü, ana sayfa, etki haritası, hızlı arama ve onay bekleyenler
- 50: Katalog ve varlık sayfası
- 51: Bildirimler ve ekip takibi
- 52: Kullanıcılar, makine hesapları ve denetim kayıtları

## Kolon düzeyinde etki

Amaç, "bu tablo etkileniyor" yerine "bu kolonu şunlar kullanıyor" diyebilmek ve bunu elle veri girişi olmadan yapmak.

- **Talep:** Tabloda hangi kolonun silineceği, adının veya türünün değişeceği seçilir. Seçilmezse bütün tablo değişiyor sayılır.
- **Etki:** Kolonu kullandığı bilinenler ve ne kullandığı bilinmeyenler etkilenir, yalnızca başka kolonları kullananlar listeye girmez. Sonraki adımlar varlık düzeyindedir.
- **Puan:** 0-100 arası, nedenlerinin toplamıdır. Olasılık değildir, puanlar başlangıç önerisidir ve kullanımla ayarlanabilir.

| Neden | Puan |
|---|---|
| Etkilenen ekip | 1 ekip 10, 2 ekip 30, 3 ve üstü 40 |
| Etkilenen her varlık | 5, en fazla 30 |
| Silme, ad değişikliği veya varlığın bütünü | 20 |
| Yalnızca tür değişikliği | 10 |
| Kolon kullanımı belirsiz olan varsa | 10 |

  0 Düşük, 1-49 Orta (1 onay), 50 ve üstü Yüksek (2 onay). Katalogda olmayan varlık veya kolon varsa puan verilmez.
- **Kanıt:** Bir kolon için üç cevap vardır: kullanılıyor, bilinmiyor, bilinen kullanan yok. Bilinmeyen hiçbir zaman "kullanılmıyor" sayılmaz.
- **Gizlilik:** Ekip betiği kendi ortamında çalıştırır. ChangeGuard'a yalnızca adlar gelir, veri ve veritabanı şifresi gelmez.

Adımlar (her birinin tasarımı ayrıca onaylanır):

- 53: Tabloları, view'ları, kolonları ve foreign key'leri PostgreSQL'den alma
- 54: Servislerin kullandığı kolonları çalışan sorgulardan alma. CSV ile yükleme ayrı, küçük bir adım
- 55: Talepte kolon değişikliği (silme, ad veya tür değiştirme) ve etkisi
- 56: Nedenleriyle birlikte risk puanı
- 57: Makinelerin tablo ve kolon adıyla etki sorması (`impact:read`)
- 58: Değişen SQL dosyalarını okuyan betik ve GitHub PR yorumu
