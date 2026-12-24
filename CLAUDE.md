# ChangeGuard

Enterprise Data & Change Impact Guardian. Yaklaşık sekiz servisli bir .NET mikroservis projesi; şu an yalnızca Identity Service var.
Sahibi, backend geliştiriciden sistem mimarına ilerlemek için öğrenerek geliştiriyor.

## Çalışma şekli

- Türkçe, sade ve kısa anlat. Her adımda ne yapıldığını ve neden yapıldığını söyle.
- Adım adım ilerle. Yeni bir adıma başlamadan tasarımını anlat ve onay al.
- Birden fazla makul seçenek varsa artı ve eksileriyle göster, bir öneri yap.
- Şu an ihtiyaç duyulmayan katman, paket veya soyutlama ekleme.
- Hatayı önce başarısız bir testle göster, sonra düzelt.
- `dotnet test` geçmeden commit etme. Commit ve push'tan önce onay al.
- Commit mesajları İngilizce ve Conventional Commits biçiminde: `feat:`, `fix:`, `chore:`, `ci:`.

## Güvenlik

- Repo public. Şifre, anahtar veya token hiçbir dosyaya ya da commit'e girmez.
- `.env` dosyasını okuma. `dotnet user-secrets list` çalıştırma, gizli değerleri ekrana yazar.
- `docker compose down -v` çalıştırma, geliştirme veritabanını siler.

## Teknoloji

- .NET 10 LTS. SDK `global.json` ile sabit. `net10.0` ile uyumlu 10.x paketleri kullan ve `--version` belirt; sürümsüz `dotnet add package` 11.x seçip hata verir.
- PostgreSQL 18, Docker Compose ile. Tek sunucu, servis başına ayrı veritabanı.
- EF Core + Npgsql, ASP.NET Core Identity, xUnit + Testcontainers.
- `dotnet-ef` yerel araç olarak `dotnet-tools.json` içinde.

## Komutlar

Repo kökünden çalıştır. Docker Desktop açık olmalı.

```powershell
docker compose up -d --wait
dotnet build
dotnet test
dotnet run --project src/Services/IdentityService --launch-profile http   # http://localhost:5243
dotnet ef migrations add <Ad> --project src/Services/IdentityService --output-dir Infrastructure/Persistence/Migrations
dotnet ef database update --project src/Services/IdentityService
```

## Mimari kararlar

- Servis başına tek proje; katmanlar klasörlerle ayrılır (Controllers, Infrastructure/...). Klasör ancak içine kod girecekse açılır.
- Kullanıcı kimlikleri `Guid`. E-posta aynı zamanda kullanıcı adı ve veritabanında benzersiz.
- JWT RS256 ile imzalanır: yalnızca Identity token üretir, diğer servisler açık anahtarla doğrular. Ömür 15 dakika, refresh token yok.
- 5 hatalı girişte 5 dakika kilit. Login hatalarının hepsi aynı 401'i döner.
- Roller `Admin` ve `User`, migration ile eklenir. Yeni kayıt `User` olur. Roller token'a `role` claim'i olarak girer; rol değişikliği yeni token alınınca geçerli olur.
- Rol verme ve alma: `PUT` / `DELETE /api/users/{id}/roles/{role}`, yalnızca Admin. Son Admin'in rolü alınamaz (409).
- İlk Admin: servis açılırken `Identity:AdminEmail` ayarındaki kayıtlı kullanıcıya Admin verilir. Ayar isteğe bağlıdır ve user-secrets içinde tutulur.
- Gizli ayarlar user-secrets içinde: `ConnectionStrings:IdentityDb`, `Jwt:PrivateKey`. Testler bunlara bağlı değildir, kendi veritabanını ve anahtarını üretir.
- `Microsoft.Bcl.Cryptography` 10.0.16 bilerek doğrudan eklendi: JwtBearer'ın dolaylı getirdiği 10.0.2'de GHSA-jhxf-6qff-p2jg açığı var. Üst paket düzeltilmiş sürümü isteyene kadar kaldırma.

## Bilinen eksikler

- Kayıttaki 409 cevabı e-postanın kayıtlı olduğunu belli eder. Güvenlik sıkılaştırma aşamasında ele alınacak.

## Durum (24 Aralık 2026)

Adım 1-11 tamam, son özellik commit'i `6b4fdfa`: health check, PostgreSQL, Identity tabloları, register, login, `/api/auth/me`, GitHub Actions ile CI, rol tabanlı yetkilendirme (RBAC). 20 entegrasyon testi geçiyor.

Sıradaki adım henüz belirlenmedi. Baştaki proje planı repoda yok; servis sırasına karar vermeden önce kullanıcıdan iste.

Bir adım tamamlandığında bu bölümü güncelle.
