# ChangeGuard

Enterprise Data & Change Impact Guardian. Yaklaşık sekiz servisli bir .NET mikroservis projesi; şu an Identity, Catalog, ChangeRequest, Impact (Etki Analizi), Approval (Onay), Notification (Bildirim), Audit (Denetim Kaydı) servisleri ve ApiGateway var. Servis planı: `docs/plan.md`.
Sahibi, backend geliştiriciden sistem mimarına ilerlemek için öğrenerek geliştiriyor.

## Çalışma şekli

- Türkçe, sade ve kısa anlat. Her adımda ne yapıldığını ve neden yapıldığını söyle.
- Adım adım ilerle. Yeni bir adıma başlamadan tasarımını anlat ve onay al.
- Birden fazla makul seçenek varsa artı ve eksileriyle göster, bir öneri yap.
- Şu an ihtiyaç duyulmayan katman, paket veya soyutlama ekleme.
- Hatayı önce başarısız bir testle göster, sonra düzelt.
- `dotnet test` ve arayüz değiştiyse `npm test` geçmeden commit etme. Commit ve push'tan önce onay al.
- Commit mesajları İngilizce ve Conventional Commits biçiminde: `feat:`, `fix:`, `chore:`, `ci:`.

## Güvenlik

- Repo public. Şifre, anahtar veya token hiçbir dosyaya ya da commit'e girmez.
- `.env` dosyasını okuma. `scripts/setup-databases.ps1` onu okuduğu için bu betiği kullanıcı çalıştırır. `dotnet user-secrets list` çalıştırma, gizli değerleri ekrana yazar.
- `docker compose down -v` çalıştırma, geliştirme veritabanını siler.

## Teknoloji

- .NET 10 LTS. SDK `global.json` ile sabit. `net10.0` ile uyumlu 10.x paketleri kullan ve `--version` belirt; sürümsüz `dotnet add package` 11.x seçip hata verir.
- PostgreSQL 18, Docker Compose ile. Tek sunucu, servis başına ayrı veritabanı.
- RabbitMQ 4, Docker Compose ile. Yönetici şifresi `.env` içinde `RABBITMQ_PASSWORD`.
- EF Core + Npgsql, ASP.NET Core Identity, xUnit + Testcontainers.
- Node.js 26 LTS ve npm, yalnızca web arayüzü için.
- `dotnet-ef` yerel araç olarak `dotnet-tools.json` içinde.

## Komutlar

Repo kökünden çalıştır. Docker Desktop açık olmalı.

```powershell
docker compose up -d --wait                                 # veritabanı, RabbitMQ, posta kutusu ve izleme ekranı; servisler dotnet run ile
docker compose --profile apps up -d --build --wait         # hepsi ve bütün servisler, http://localhost:5250
docker compose --profile apps stop                         # hepsini durdurur, veriler kalır
powershell -ExecutionPolicy Bypass -File scripts/setup-databases.ps1   # ilk kurulumda, her yeni migration ve messaging değişikliği sonrasında, servisler kapalıyken
powershell -ExecutionPolicy Bypass -File scripts/add-sample-data.ps1   # isteğe bağlı örnek katalog, denemesi docs/demo.md içinde; Admin ve ikinci kullanıcının şifresini sorar, kullanıcı çalıştırır
dotnet build
dotnet test
dotnet run --project src/Services/IdentityService --launch-profile http   # http://localhost:5243
dotnet run --project src/Services/CatalogService --launch-profile http    # http://localhost:5244
dotnet run --project src/Services/ChangeRequestService --launch-profile http   # http://localhost:5245
dotnet run --project src/Services/ImpactService --launch-profile http     # http://localhost:5246
dotnet run --project src/Services/ApprovalService --launch-profile http   # http://localhost:5247
dotnet run --project src/Services/NotificationService --launch-profile http   # http://localhost:5248
dotnet run --project src/Services/AuditService --launch-profile http   # http://localhost:5249
dotnet run --project src/Services/ApiGateway --launch-profile http   # http://localhost:5250
npm --prefix src/Web ci          # web arayüzünün paketleri, ilk kurulumda
npm --prefix src/Web run dev     # http://localhost:5173, gateway 5250 açıkken
npm --prefix src/Web run build   # tip kontrolü ve derleme
npm --prefix src/Web test
dotnet ef migrations add <Ad> --project src/Services/IdentityService --output-dir Infrastructure/Persistence/Migrations
dotnet ef migrations add <Ad> --project src/Services/CatalogService --output-dir Infrastructure/Persistence/Migrations
```

## Mimari kararlar

- Servis başına tek proje; katmanlar klasörlerle ayrılır (Controllers, Infrastructure/...). Klasör ancak içine kod girecekse açılır.
- Kullanıcı kimlikleri `Guid`. E-posta aynı zamanda kullanıcı adı ve veritabanında benzersiz.
- JWT RS256 ile imzalanır: yalnızca Identity token üretir, diğer servisler açık anahtarla doğrular. Ömür 15 dakika, refresh token yok.
- Identity açık anahtarını `/.well-known/openid-configuration` ve `/.well-known/jwks.json` ile yayınlar. Diğer servisler `Jwt:MetadataAddress` ayarındaki adresten alıp önbellekte tutar.
- Identity dışındaki servislerde her endpoint varsayılan olarak token ister (fallback policy); yalnızca `/health` açıktır.
- Token doğrulama ve "her endpoint token ister" kuralı ortak kitaplıkta: `src/Shared/ChangeGuard.Authentication`. Identity dışındaki servisler `builder.AddIdentityTokenAuthentication()` ile kullanır. Ortak kitaplığa iş kuralı veya veri modeli konmaz.
- Başka servise istek atan kod ortak: `src/Shared/ChangeGuard.ServiceClients` (`AddServiceClient`, `SendAsUserAsync`). Kullanıcının token'ını iletir, 5 saniye sınırı koyar, 404 için `null`, diğer hatalar için `ServiceUnavailableException` verir. Geliştirme dışında adres `https` olmalıdır. Modeller her serviste kalır.
- Impact servisinin veritabanı ve gizli ayarı yoktur. `/health` yalnızca servisin kendisini gösterir, bağlı servisleri kontrol etmez.
- `GET /api/change-requests/{id}/impact`: talepteki varlıklardan başlayıp Catalog'a kat kat sorar, sonucu saklamaz. Analiz en fazla 15 saniye (`Analysis:TimeoutSeconds`); eksik sonuç yerine 503 döner. Her varlığın `uses` alanı, etkilenme nedenini (değişen veya etkilenen hangi varlıkları kullandığını) gösterir. `GET /api/assets/{id}/impact` aynı analizi talep açmadan tek varlık için yapar (gateway'de Impact'e gider).
- Risk puanı (`score`, 0-100) `Risk` sınıfında hesaplanır, nedenleri (`reasons`) toplamını verir. Etkilenen yoksa 0. Varsa: ekip 1/2/3+ için 10/30/40, varlık başına 5 (en fazla 30), silme, ad değişikliği veya bütün varlık 20, yalnızca tür değişikliği 10, kolonu belirsiz kullanan varsa 10. 0 `Low`, 1-49 `Medium`, 50 ve üstü `High`. Birden fazla ekip veya 5'ten fazla varlık her zaman en az 50 eder; puanlar değişirse bu korunmalıdır. Seçilen varlık veya kolon Catalog'da yoksa puan verilmez, sonuç zaten `High` değilse `Unknown` olur. Puan bir olasılık değildir.
- Etkide kolonlar: talepte kolon seçiliyse yalnızca ilk adım kolona göre daralır, sonraki adımlar varlık düzeyindedir. Kolonunu bilmediğimiz kullanan etkilenmiş sayılır. Nedeni `columnUsages` gösterir. Kolonları seçilmiş tablo başka bir değişiklikten de etkileniyorsa bütün kullananları etkilenir. Katalogda artık olmayan kolon (`missingColumns`) silinmiş varlık gibi riski `Unknown` yapar.
- `POST /api/change-requests/{id}/approval` onayı başlatır (talebin sahibi veya Approver); o anki etki `jsonb` kolonunda saklanır; Adım 49'dan önceki kayıtlarda `uses`, Adım 56'dan öncekilerde puan yoktur. Talep başına tek onay kaydı vardır. Impact çağrısının sınırı 20 saniyedir, çünkü analiz 15 saniye sürebilir.
- Karar: `POST /api/change-requests/{id}/approval/approve` ve `/reject` (gerekçe zorunlu), yalnızca Approver ve talebin sahibi olmayan (403). Low ve Medium 1, High ve Unknown 2 onay ister; tek ret reddeder. Kurallar `Approval` sınıfındadır, ihlali 409. Her kararda talebin hâlâ gönderilmiş olduğu ChangeRequest'e sorulur. Eşzamanlı kararlardan biri 409 alır, tekrar denenir. `GET /api/approvals` listesi `status`, `changeRequestId` (en fazla 100) ve `awaitingMe` (kullanıcının hâlâ karar verebileceği) ile süzülür. İptal edilen talebin onayı `Pending` kalabilir, bu yüzden arayüz talebin durumunu da sorar (`useDecisions`).
- Olaylar ortak: `src/Shared/ChangeGuard.Messaging`. `db.AddEvent(tür, kişi, içerik)` olayı ve işlemi yapanı (`actor`) asıl değişiklikle birlikte `OutboxMessages` tablosuna yazar, arka plandaki `OutboxPublisher` RabbitMQ'daki `changeguard.events` exchange'ine gönderip satırı siler. Olay iki kez gelebilir; dinleyen servis `MessageId` ile tekrarı ayıklamalıdır. RabbitMQ kapalıyken servis çalışmaya devam eder.
- Olaylar: Identity `role.granted`, `role.revoked`, `password.reset`, `client.created`, `client.secret-renewed`, `client.deleted`; Catalog `asset.created`, `asset.updated` (eski değerlerle), `asset.deleted`, `asset.client-changed`, `asset.imported`, `dependency.added`, `dependency.removed`, `dependency.imported`; ChangeRequest `change-request.submitted`, `change-request.cancelled`; Onay `approval.started`, `approval.decided`, `approval.completed`. Hiçbir şey değişmediyse olay gönderilmez. Hiç gönderilmemiş taslağın iptali gizli kalır, olay üretmez.
- Ekip takibi: `GET` / `POST /api/team-subscriptions` ve `DELETE /api/team-subscriptions/{id}`. Herkes yalnızca kendi takibini görür ve siler. Ekip adı düz metindir, büyük/küçük harf fark etmez; tekrarında 409.
- Olay dinleme ortak: `builder.AddEventConsumer<THandler>(kuyruk)`. Okunamayan olay (`JsonException`) `<kuyruk>.dead` kuyruğuna ayrılır, diğer hatalarda olay 3 saniye sonra yeniden denenir. Kuyruk yoksa servis çalışmaya devam eder ve 3 saniyede bir yeniden dener.
- RabbitMQ yetkileri: kuyruklar, hangi olayların hangi kuyruğa gittiği ve servis başına yetkiler `messaging/definitions.json` içindedir; `scripts/setup-databases.ps1` yönetici (`changeguard`) olarak yükler. Her servis PostgreSQL ile aynı adlı kullanıcıyla (`identity_service` gibi) bağlanır; ya yalnızca kendi olaylarını gönderir ya da yalnızca kendi kuyruğunu okur, hiçbir şey oluşturamaz veya silemez. `amq.default` için yazma yetkisi verilmez, yoksa servis başka bir kuyruğa doğrudan yazabilir. Yeni olay ön eki, kuyruk veya dinlenen olay türü bu dosyaya ve `tests/Messaging.IntegrationTests` içine eklenir, sonra betik yeniden çalışır; yetkisi olmayan olay outbox'ta kalır ve arkasındakileri bekletir. Dosyadan silinen bağlantı RabbitMQ'dan kendiliğinden silinmez. Testler (`TestBroker`) aynı dosyayı kullanır.
- Bildirimler: `GET /api/notifications?unreadOnly=` ve `PUT /api/notifications/{id}/read`; birden fazlası için `PUT /api/notifications/read` (en fazla 100 kimlik, arada gelen yeni bildirim okunmuş sayılmasın diye). Herkes yalnızca kendisininkini görür. Onay başlayınca ve sonuçlanınca etkilenen ekipleri takip edenlere, sonuçlanınca ayrıca talebin sahibine gider. Olay ve kullanıcı birlikte benzersizdir, tekrar gelen olay ikinci bildirim oluşturmaz.
- Denetim: Audit servisi bütün olayları (`#`) dinleyip `AuditEntries` tablosunda saklar; yeni bir olay türü için değişiklik gerekmez. `GET /api/audit-entries?type=&actorId=&from=&to=` yalnızca Admin. Değiştiren veya silen endpoint yoktur.
- Gateway (`src/Services/ApiGateway`, YARP): yollar `appsettings.json` içindeki `ReverseProxy:Routes`, servis adresleri `ReverseProxy:Clusters` altında. Yeni bir endpoint yolu eklenince buraya da eklenmelidir, yoksa dışarıdan 404 döner. `/.well-known` bilerek yönlendirilmez, servisler onu doğrudan Identity'den alır. Veritabanı ve gizli ayarı yoktur.
- İstek sınırı gateway'de: kayıt ve giriş IP başına dakikada 20 (`RateLimits:SignInsPerMinute`, şifre sıfırlama ve makine token'ı dahil), hepsi kullanıcı veya IP başına 300 (`RateLimits:RequestsPerMinute`). IPv6'da /64 ağı tek adres sayılır.
- Web arayüzü: `src/Web` (React, TypeScript, Vite), metinleri Türkçe. Dockerfile derleyip gateway'in `wwwroot` klasörüne koyar, adres http://localhost:5250. `dotnet run` ile açılan gateway arayüzü sunmaz; geliştirirken `npm run dev` kullanılır (http://localhost:5173, `/api` isteklerini 5250'ye iletir). Gateway'de başka hiçbir şeyin cevaplamadığı adres arayüzü açar, `/api` ve `/.well-known` hariç. Content Security Policy yalnızca kendi dosyalarımızı çalıştırır; satır içi script ve stil kullanılmaz.
- Arayüzde oturum: token `sessionStorage` içinde, yalnızca o sekmede durur. Süresi dolunca veya 401 gelince giriş ekranı açılır, adres değişmez. Token içindeki bilgi yalnızca göstermek içindir, yetkiye servisler karar verir. İstekler `useSession().request` ile atılır.
- Giriş, kayıt (`/register`) ve şifre yenileme (`/forgot-password`) ekranları yalnızca giriş yapmamış kişiye açılır. Son ikisi aynı bileşendir (`EmailCodePage`): önce e-posta, sonra kod ve şifre; başarılıysa giriş kendiliğinden yapılır. Metin her adres için aynıdır, hesabın olup olmadığını belli etmez. Şifre kuralları `PasswordField` içinde yalnızca yardım içindir, son söz Identity servisinindir; kural değişirse ikisi de güncellenir.
- Arayüz veriyi `useLoad` ile okur, `useAction` ile değiştirir; değişiklikten sonra, başarısız olsa da, sayfa yeniden yüklenir. Hangi düğmenin görüneceği yalnızca kolaylık içindir, kuralları servisler denetler. Onay başladıysa o andaki etki gösterilir. İptal edilen talebin onayı "Onaylandı" diye gösterilmez. Etki hesaplanamazsa hata gösterilir, "etkilenen yok" denmez. Aynı şekilde ana sayfada cevap eksikse "beklenen iş yok" denmez.
- Arayüz iskeleti `Shell` (sol menü, telefonda açılır menü, Ctrl+K ile `QuickSearch`). Etki haritası `ImpactMap` kendi çizimimizdir, grafik paketi yoktur; yalnızca bir önceki adımdan gelen bağlantıları çizer, 60 varlıktan fazlasında ve telefonda liste görünür. Süzgeçler sayfa adresinde durur. Simgeler `Icon` içindedir. Varlık sayfasında (`/catalog/{id}`) `Neighbors` komşuları gösterir; satır yüksekliği hem orada hem `style.css` içindedir.
- Arayüzde bildirimler `/notifications` sayfasındadır. Menüdeki okunmamış ve onay bekleyen sayıları her sayfa değişiminde ve dakikada bir yenilenir (`useEveryMinute`). Ekip takibi (`FollowedTeams`) hem orada hem varlık sayfasındadır.
- Yönetim sayfaları `/admin/users`, `/admin/clients` ve `/admin/audit` yalnızca Admin'e görünür. Yönetici rolü, anahtar yenileme ve silme ikinci bir soruyla yapılır. Gizli anahtar yalnızca sayfanın belleğinde durur, kapatılınca kaybolur. Varlığı makineye devretme varlık sayfasındadır (`AssetManager`). Olayların Türkçe cümleleri `audit.ts` içindedir: yeni olay türü oraya da eklenir, eklenmezse ham hâliyle görünür. Yeni makine izni `labels.ts` içindeki `clientPermissions`'a da eklenir.
- npm paketleri sabit sürümle eklenir ve kurulurken kendi programlarını çalıştıramaz (`.npmrc`).
- Veritabanı yetkileri: tabloları yönetici (`changeguard`) oluşturur, servis yalnızca kendi veritabanına bağlanan ayrı bir kullanıcıyla (`identity_service` gibi) çalışır ve tablo yapısını değiştiremez. Audit yalnızca ekler ve okur. Yetkiler `database/grant-service.sql` içindedir. Yeni tablo yetkisiz başlar, bu yüzden her migration'dan sonra `scripts/setup-databases.ps1` çalışır; betik servis şifrelerini her seferinde yeniler ve user-secrets'a yazar. Testler (`TestDatabase`) aynı dosyayla aynı kısıtlı yetkileri kullanır.
- Kapsayıcılar: bütün servisler tek `Dockerfile` ile paketlenir (`SERVICE` argümanı), `apps` profiliyle açılır ve dışarıya yalnızca gateway açıktır. Yalnızca yerel kullanım içindir: servisler birbirine şifresiz bağlandığı için `Development` ortamında çalışır. Bağlantı bilgilerini `scripts/setup-databases.ps1`, Git'e girmeyen `.secrets/` klasörüne yazar; Identity'nin anahtarı user-secrets'tan salt okunur bağlanır. Başlatma komutunda kabuk (`sh`) kullanılmaz, çünkü adında `-` olan ayarları düşürür. Yeni servis eklenince `docker-compose.yml` dosyasına da eklenir.
- İzleme ortak: `src/Shared/ChangeGuard.Monitoring`, her servis `builder.AddMonitoring()` ile kullanır (OpenTelemetry). İzler ve loglar `Monitoring:Endpoint` adresine (OTLP/gRPC) gider; ayar yoksa gönderilmez, geliştirme dışında `https` olmalıdır. Yerelde ekran Aspire Dashboard: http://localhost:18888, şifresizdir ve kapanınca verileri silinir. Ekran kapalıyken servisler çalışmaya devam eder. Metrik toplanmaz.
- İz kuyrukta kopmasın diye isteğin iz kimliği `OutboxMessages.TraceParent` kolonunda saklanır; `OutboxPublisher` izi oradan sürdürür, dinleyen servise RabbitMQ istemcisi taşır. `/health` istekleri ve arka plandaki saniyelik sorgular izlenmez; SQL ve HTTP istemci logları ekrana gönderilmez, çünkü izlerde zaten vardır.
- Testlerdeki sahte Identity, token üretimi, durdurulup açılabilen RabbitMQ (`TestBroker`) ve iz toplayıcı (`TestTraces`) ortak: `tests/ChangeGuard.Testing`.
- Varlıklar `/api/assets` altında: türler `Service`, `Database`, `Table`, `View`, `Report`, `Queue`, `ExternalApi`, `Application`, `File`. Giriş yapan herkes okur, yalnızca Admin ekler ve değiştirir. Tür ve ad birlikte benzersizdir (büyük/küçük harf fark etmez), tekrarında 409. `GET /api/assets?search=&type=&ownerTeam=` adın bir bölümünü arar, tür ve ekiple süzer; her varlık için onu kaç varlığın kullandığını (`dependentCount`) döner. `GET /api/assets/teams` ekip adlarını ve varlık sayılarını verir. Ekip adını PostgreSQL karşılaştırır, çünkü `İ` gibi harfler .NET'te farklı dönüşebilir. Sorumlu ekip şimdilik düz metin.
- Bağımlılık "A, B'yi kullanıyor" demektir: `PUT` / `DELETE /api/assets/{id}/dependencies/{hedefId}` (Admin), `GET .../dependencies` ve `GET .../dependents` (giriş yapan herkes). Yalnızca doğrudan ilişkiler döner. Döngüye izin var, kendine bağımlılık 400. Başkalarının kullandığı varlık silinemez (409).
- Veritabanından alma: `src/Web/src/postgres-schema.sql` tabloları, view'ları, kolonları ve foreign key'leri JSON olarak yazar; ekip onu kendi ortamında çalıştırır, veritabanı şifresi ChangeGuard'a gelmez. Admin dosyayı `/catalog/import` sayfasından yükler: `POST /api/schema-imports/preview` yalnızca gösterir, `POST /api/schema-imports` kaydeder; ikisi aynı kodu (`PrepareAsync`) kullanır. Tablo, veritabanındaki adıyla (`Asset.ImportedFrom`, `ImportedAs`) bulunur, bu yüzden katalogda adı değişebilir. Yeni tabloya ekip gerekir, eskisinin ekibi değişmez. Artık olmayan tablo silinmez, `missing` içinde döner. Yalnızca yüklemeyle gelen bağlantılar (`ImportedFromDatabase`) silinir veya güncellenir. Olay tek ve toplu: `asset.imported`. Kullanımı `docs/import.md`.
- Sorgulardan öğrenme: `src/Web/src/postgres-queries.sql`, `pg_stat_statements` kaydından hangi veritabanı kullanıcısının hangi tablo ve kolonları kullandığını yazar; sorgu metinleri dosyaya girmez. Emin olunamayan her şey kullanılıyor veya bilinmiyor sayılır. Admin `/catalog/import/queries` sayfasında (`POST /api/usage-imports/preview` ve `POST /api/usage-imports`) her kullanıcının hangi servis olduğunu bir kez seçer (`DatabaseUser`, servis değilse `AssetId` boş); karar verilmemiş kullanıcı varsa 400. Görülen kolonlar `ObservedColumn` içinde son görülme tarihiyle durur, adı boş olan satır "kolonlarını yazmayan sorgu" demektir. Hiçbir şey silinmez, eski dosya tarihi geri almaz. Olay: `dependency.imported`.
- Kolonlar: `GET /api/assets/{id}/columns` her kolonu ve onu kullandığı bilinenleri, `unknownUsers` içinde de hangi kolonu kullandığı bilinmeyenleri döner. Veritabanı yapısından gelen kolonlar `AssetDependency.Columns`, sorgulardan gelenler `ObservedColumn` içindedir. İkisi de yoksa "bilinmiyor" demektir, "kullanmıyor" diye gösterilmez.
- Toplu sorgu: `POST /api/assets/dependents/search` (1-500 kimlik), verilen varlıklardan en az birini doğrudan kullananları döner. Hangisinin hangisini kullandığı `usages`, Catalog'da olmayanlar `missingAssetIds` içinde bildirilir.
- Kolon süzgeci: aynı sorgudaki `columns` (`assetId`, `names`) verilen tablolarda yalnızca o kolonları kullananlar ve ne kullandığı bilinmeyenler (`unknownColumns`) döner. Bilinmeyen hiçbir zaman dışarıda bırakılmaz. Katalogda olmayan kolon `missingColumns` içindedir.
- Değişiklik talepleri `/api/change-requests` altında. Sahibin kimliği ve e-postası token'dan alınıp saklanır. Gönderilmemiş talebi yalnızca sahibi görür (Admin dahil başkasına 404); gönderileni herkes görür ama yalnızca sahibi değiştirir (403). Liste `search` (başlıkta), `status`, `mine` ve `id` (en fazla 100, tekrarlanabilir) ile süzülür.
- Taslağa varlık: `PUT` / `DELETE /api/change-requests/{id}/assets/{varlıkId}`. Eklerken Catalog'a (`Catalog:BaseUrl`) kullanıcının token'ıyla sorulur; varlığın adı ve türü kopyalanıp saklanır. Catalog 5 saniyede cevap vermezse veya hata dönerse 503.
- Kolon değişikliği: `PUT /api/change-requests/{id}/assets/{varlıkId}/column-changes` listeyi bütünüyle değiştirir (`Delete`, `Rename`, `ChangeType`; kolon başına bir değişiklik, en fazla 100). Kolonlar Catalog'a sorulur, o andaki tür de saklanır (`ColumnChanges`, `jsonb`). Boş liste "varlığın bütünü değişiyor" demektir. Yeni kolon ekleme bilerek yoktur.
- `POST /api/change-requests/{id}/submit` ve `/cancel`. Aşama kuralları `ChangeRequest` sınıfındadır, ihlali 409 döner. Eşzamanlı değişiklikler PostgreSQL `xmin` ile yakalanır ve 409 döner. Gönderirken Catalog'a yeniden sorulmaz.
- Kayıt iki adımlıdır: `POST /api/auth/register` yalnızca e-posta alır ve hesap olsa da olmasa da aynı 202'yi döner; e-postayla kod gider. `POST /api/auth/confirm` kod ve şifreyle hesabı oluşturur. Şifre bilerek ikinci adımdadır, yoksa başkasının adresiyle kaydolan biri onun onaylamasını bekleyebilirdi. Kod 24 saat geçerli, tek kullanımlık, veritabanında yalnızca özeti durur. Adres başına saatte en fazla 5 e-posta.
- Şifre sıfırlama iki adımlıdır: `POST /api/auth/forgot-password` yalnızca e-posta alır, hesap olsa da olmasa da aynı 202'yi döner ve ikisinde de e-posta gider. `POST /api/auth/reset-password` kod ve yeni şifreyi alır (204). Kod 1 saat geçerli, tek kullanımlık, `PasswordResetRequests` tablosunda yalnızca özeti durur; adres başına saatte en fazla 5 e-posta. Kod istekteki adrese değil, hesapta kayıtlı adrese gider, çünkü farklı karakterler aynı harfe dönüşebilir. Şifre değişince kilit kalkar, adresin diğer kodları silinir ve haber e-postası gider.
- Makine hesapları (`ApiClients`): CI gibi programlar için. `GET` / `POST /api/clients`, `POST /api/clients/{id}/secret` (yenileme) ve `DELETE /api/clients/{id}` yalnızca Admin. Gizli anahtar yalnızca oluşturma ve yenileme cevabında görünür, veritabanında özeti durur; yenilenince eskisi hemen geçersiz olur. Program `POST /api/auth/token` ile 15 dakikalık token alır. Bu token'ın hedef kitlesi (`aud`) `changeguard-clients`'tır, kullanıcı token'ı `changeguard` ister; bu yüzden makine, açıkça izin verilmeyen her yerde 401 alır.
- Makine izinleri: hesap açılırken seçilir (`permissions`, en az bir tane), sonradan değişmez ve token'a `permission` claim'i olarak girer. İzin aynı zamanda policy adıdır: `[Authorize(Policy = ClientPermissions.ReadApprovals)]` yazılan adres yalnızca o izni olan makineyi kabul eder, kullanıcıyı kabul etmez. Yeni izin üç yere eklenir: `ClientPermissions` (ortak kitaplık), `ClientPermissionNames` (Identity) ve gateway yolundaki `AuthorizationPolicy`.
- `approvals:read`: `GET /api/change-requests/{id}/approval/status` yalnızca durumu döner: `NotStarted`, `Pending`, `Approved`, `Rejected` veya `Cancelled`. Yayın yalnızca `Approved` ise yapılmalıdır. Onaylanmış talep sonradan iptal edilebildiği için durum her seferinde ChangeRequest'e de sorulur (`/api/change-requests/{id}/status`, gateway'den makineye açık değildir); ulaşılamazsa 503.
- `catalog:sync`: `PUT /api/catalog-sync` bir varlığı ve kullandıklarını (`uses`, tür ve adla) tek istekle bildirir. Varlık yoksa oluşturulur ve sahibi o makine olur (`Asset.ManagedByClientId`); başka makinenin veya elle eklenmiş varlığın eşitlenmesi 409. Admin `PUT /api/assets/{id}/client/{makineId}` ile devreder, `DELETE /api/assets/{id}/client` ile geri alır (`asset.client-changed`). Eşitleme yalnızca makinenin bildirdiği bağlantıları siler (`AssetDependency.DeclaredByClient`), Admin'in eklediğine dokunmaz. Katalogda olmayanlar `missing` içinde döner; eksik varken hiçbir bağlantı silinmez, çünkü adı değişmiş olabilir ve bağlantıyı unutmak riski gizler. Aynı istek tekrar gelirse olay üretilmez.
- `impact:read`: `POST /api/impact-checks` (Impact) tablo ve kolonları veritabanındaki adlarıyla alır (`database`, `tables`; kolonsuz tablo bütünüyle değişiyor demektir) ve talep açmadan etkiyi döner, hiçbir şey saklanmaz. Adı büyük/küçük harf dahil aynı olmalıdır; şema verilmezse o adı taşıyan bütün tablolar sayılır. Katalogda bulunamayan tablo `tables` içinde boş `assets` ile döner ve risk `Unknown` olur. Impact, makinenin token'ıyla Catalog'a sorar: `POST /api/assets/tables/search` yalnızca bu izne, `dependents/search` kullanıcıya ve bu izne açıktır (`ClientPermissions.UserOrReadImpact`). İkisi de gateway'den makineye kapalıdır.
- Olaydaki `actor.name` kullanıcıda e-posta, makinede hesap adıdır.
- CI bağlantısı: `scripts/changeguard.sh` (`sync` ve `check`) ekiplerin reposuna kopyalanır, kullanımı `docs/ci.md`, örnekleri `docs/examples/` içinde. `changeguard.json` varlıkların listesidir ve API isteğiyle aynı biçimdedir. `check` yalnızca `Approved` cevabında başarılıdır, cevap alınamazsa yayın durur. Gizli anahtar ve token komut satırı argümanı olarak verilmez. Testleri (`tests/Scripts.IntegrationTests`) betiği bir Linux kapsayıcısında sahte bir sunucuya karşı çalıştırır. `*.sh` dosyaları `.gitattributes` ile LF kalır, yoksa Windows'ta bozulur.
- PR yorumu: `changeguard.sh comment <veritabanı> [dosya...]` değişen PostgreSQL dosyalarını CI makinesinde okur (`scripts/changeguard.jq`), ChangeGuard'a yalnızca tablo ve kolon adlarını sorar, sonucu PR'a tek yorum olarak yazar ve günceller. Okunamayan komut (`EXECUTE`, `DROP SCHEMA`, başka veritabanının yazımı) hiçbir zaman sessizce atlanmaz: yorumda gösterilir ve risk `High` değilse bilinmiyor olur. Aynı dosyaların oluşturduğu tablo veya kolon, katalog da onu bilmiyorsa sayılmaz. Herkese açık repoda etkilenenlerin adları yoruma ve loglara yazılmaz (`CHANGEGUARD_SHOW_NAMES=true` ile yazılır). Yalnızca `github-actions[bot]` kullanıcısının yorumunu günceller. Riskten dolayı PR'ı durdurmaz. Yorumdaki metinler arayüzdekilerle (`labels.ts`) aynı kalmalıdır.
- E-posta metinleri Türkçedir. E-posta `Smtp` ayarlarıyla MailKit üzerinden gider; geliştirme dışında şifreli bağlantı (STARTTLS) zorunludur. Yerelde Mailpit hepsini yakalar: http://localhost:8025. Gönderilemezse 503 döner, hiçbir şey kaydedilmez.
- 5 hatalı girişte 5 dakika kilit. Login hatalarının hepsi aynı 401'i döner. Hesap yoksa veya kilitliyse de şifre özeti hesaplanır, cevap süresi hesabı belli etmesin diye.
- Roller `Admin`, `Approver` ve `User`, migration ile eklenir. Admin otomatik `Approver` olmaz. Yeni kayıt `User` olur. Roller token'a `role` claim'i olarak girer; rol değişikliği yeni token alınınca geçerli olur.
- Kullanıcı listesi: `GET /api/users?search=&role=` (e-postanın bir bölümü), yalnızca Admin. Rol verme ve alma: `PUT` / `DELETE /api/users/{id}/roles/{role}`, yalnızca Admin. Son Admin'in rolü alınamaz (409).
- İlk Admin: servis açılırken `Identity:AdminEmail` ayarındaki, e-postası doğrulanmış kullanıcıya Admin verilir. Ayar isteğe bağlıdır ve user-secrets içinde tutulur.
- Gizli ayarlar user-secrets içinde: olay gönderen veya dinleyen her serviste (Impact dışında hepsi) `RabbitMq:Password`; Identity için `ConnectionStrings:IdentityDb` ve `Jwt:PrivateKey`, Catalog için `ConnectionStrings:CatalogDb`, ChangeRequest için `ConnectionStrings:ChangeRequestDb`, Approval için `ConnectionStrings:ApprovalDb`, Notification için `ConnectionStrings:NotificationDb`, Audit için `ConnectionStrings:AuditDb`. Testler `Testing` ortamında çalışır, user-secrets okumaz; kendi veritabanını ve anahtarını üretir.
- `Microsoft.Bcl.Cryptography` 10.0.16 bilerek doğrudan eklendi: JwtBearer'ın dolaylı getirdiği 10.0.2'de GHSA-jhxf-6qff-p2jg açığı var. Üst paket düzeltilmiş sürümü isteyene kadar kaldırma.

## Bilinen eksikler

- Fonksiyonların içindeki sorgular ve kaydın kapsadığı sürede çalışmayan işler kolon kullanımında görünmez. Aynı veritabanı kullanıcısını paylaşan servisler ayırt edilemez. Etki analizinde yalnızca ilk adım kolon düzeyindedir: kolonu okuyan bir view'ın veya servisin bütün kullananları etkilenmiş görünür.
- Ele geçirilen bir servis kendi olaylarını uydurabilir (örneğin Approval sahte `approval.completed` gönderebilir), ama başka bir servisinkileri gönderemez.
- Şifre değişince veya makine hesabı silinince eski token hemen geçersiz olmaz, süresi bitene kadar (en fazla 15 dakika) çalışır.
- Yanlış şifre denemesi kayıtlı hesapta veritabanına yazdığı için birkaç milisaniye daha uzun sürebilir.
- İstek sınırı sayaçları gateway'in belleğindedir: birden fazla gateway çalışırsa her biri ayrı sayar. Gateway'in önüne başka bir proxy konursa bütün istekler aynı IP'den görünür, o zaman forwarded headers ayarı gerekir.
- Katalog eşitlemede dosyadaki ad değişirse sistem bunu yeni bir varlık sayar, eskisi katalogda kalır. Önce Admin katalogdaki adı değiştirmelidir.
- Yerelde servislere gateway'i atlayarak doğrudan da ulaşılabilir. Yayına alırken dışarıya yalnızca gateway açılmalıdır.
- Gateway, dışarıdan gelen iz kimliğini (`traceparent`) kabul eder: istemci kendi isteğinin izlenmemesini isteyebilir. Denetim kayıtları bundan etkilenmez.

## Durum (25 Aralık 2026)

Adım 1-11 tamam, son özellik commit'i `6b4fdfa`: health check, PostgreSQL, Identity tabloları, register, login, `/api/auth/me`, GitHub Actions ile CI, rol tabanlı yetkilendirme (RBAC). 20 entegrasyon testi geçiyor.

Catalog ilk sürümü tamam: Adım 12 (iskelet, veritabanı, `/health`), Adım 13 (token doğrulama), Adım 14 (varlıklar), Adım 15 (bağımlılıklar ve varlık silme).

ChangeRequest ilk sürümü tamam: Adım 16 (iskelet, veritabanı, `/health`, token doğrulama), Adım 17 (taslak açma, düzenleme, listeleme), Adım 18 (taslağa varlık ekleme), Adım 19 (gönderme ve iptal).

Etki Analizi ilk sürümü tamam: Adım 20 (token doğrulamayı ortak kitaplığa taşıma), Adım 21 (Catalog'a toplu "kim kullanıyor?" sorgusu), Adım 22 (servis iskeleti), Adım 23 (zincir ve risk hesabı).

Onay ilk sürümü tamam: Adım 24 (Identity'ye `Approver` rolü), Adım 25 (servis iskeleti, veritabanı), Adım 26 (onay başlatma), Adım 27 (onaylama ve reddetme).

Bildirim ilk sürümü tamam: Adım 28 (RabbitMQ, Onay servisinin olayları), Adım 29 (servis iskeleti, veritabanı), Adım 30 (ekip takip etme), Adım 31 (olayları dinleme, bildirim listesi, okundu işareti).

Denetim Kaydı ilk sürümü tamam: Adım 32 (bütün servislerin olayları), Adım 33 (Denetim servisi).

API Gateway ilk sürümü tamam: Adım 34 (yönlendirme, token kontrolü), Adım 35 (istek sınırı).

Planlanan sekiz servisin ilk sürümü hazır.

Güvenlik sıkılaştırma başladı: Adım 36 (servis başına veritabanı kullanıcısı, değiştirilemeyen denetim kayıtları) ve Adım 37 (e-posta doğrulaması) tamam.

Tek komutla çalıştırma tamam: Adım 38 (Dockerfile, Compose `apps` profili, CI'da imaj derleme).

İzleme tamam: Adım 39 (ortak izleme kitaplığı, izin olaylarla taşınması, Aspire Dashboard).

Şifre sıfırlama tamam: Adım 40 (e-postayla gelen kodla yeni şifre).

Otomatik katalog tamam: Adım 41 (makine hesapları), Adım 42 (makine izinleri, onay durumunu okuma), Adım 43 (katalog eşitleme, yeni varlık türleri) ve Adım 44 (CI betiği, tanım dosyası, örnek CI adımı)..

Servis başına RabbitMQ kullanıcısı tamam: Adım 45 (ayrı kullanıcılar, kuyrukları kurulum betiğinin oluşturması)..

Web arayüzünün ilk sürümü tamam: Adım 46 (iskelet, giriş, talep listesi, Docker ve CI), Adım 47 (talep oluşturma, etki zinciri, onaylama ve reddetme), Adım 48 (kayıt ve şifre yenileme ekranları), Adım 49 (menü, ana sayfa, etki haritası, hızlı arama, onay bekleyenler, liste süzgeçleri), Adım 50 (katalog, varlık sayfası, Admin için düzenleme), Adım 51 (bildirimler, ekip takibi, Türkçe e-postalar) ve Adım 52 (kullanıcılar ve roller, makine hesapları, varlığı CI'a devretme, denetim kayıtları) tamam. .NET tarafında 554, arayüzde 98 test geçiyor.

Kolon düzeyinde etkinin ilk sürümü tamam: Adım 53 (tabloları ve kolonları PostgreSQL'den alma), Adım 54 (servislerin kullandığı kolonları çalışan sorgulardan alma), Adım 55 (talepte kolon değişikliği ve etkisi) ve Adım 56 (nedenleriyle risk puanı) tamam.

PR'a otomatik yorum tamam: Adım 57 (makinelerin tablo ve kolon adıyla etki sorması) ve Adım 58 (SQL dosyalarını okuyan betik, PR yorumu, örnek GitHub ayarı). Gerçek bir GitHub PR'ında henüz denenmedi, çünkü ChangeGuard'ın internetten ulaşılabilir olması gerekir.

**Sıradaki:** kolon kullanımını CSV'den alma (küçük adım).

Bir adım tamamlandığında bu bölümü güncelle.
