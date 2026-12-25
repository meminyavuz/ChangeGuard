# ChangeGuard'ı bir ekibin CI'ına bağlamak

Ekip, sistemlerini ve kullandıklarını kendi reposundaki `changeguard.json` dosyasına yazar. CI bu dosyayı kataloğa gönderir ve yayından önce değişiklik talebinin onaylandığını kontrol eder.

## Kurulum

1. **Makine hesabı:** Admin, arayüzdeki **Makine hesapları** sayfasından (veya `POST /api/clients` ile) hesap açar. Gizli anahtar yalnızca bu cevapta görünür.

   ```json
   { "name": "stok-ci", "permissions": ["catalog:sync", "approvals:read"] }
   ```

2. **Dosyalar:** Ekibin reposuna üç dosya kopyalanır.

   | ChangeGuard'daki dosya | Ekibin reposundaki yeri |
   |---|---|
   | `scripts/changeguard.sh` | `scripts/changeguard.sh` |
   | `docs/examples/changeguard.json` | `changeguard.json` |
   | `docs/examples/changeguard-workflow.yml` | `.github/workflows/changeguard.yml` |

3. **Ayarlar:** GitHub'da `CHANGEGUARD_URL` ve `CHANGEGUARD_CLIENT_ID` değişken (variable), `CHANGEGUARD_CLIENT_SECRET` gizli değer (secret) olarak eklenir. Gizli anahtar hiçbir dosyaya yazılmaz.

## `changeguard.json`

Bir listedir. Her varlık için:

- `name`, `ownerTeam`: ad ve sorumlu ekip.
- `type`: `Service`, `Database`, `Table`, `View`, `Report`, `Queue`, `ExternalApi`, `Application` veya `File`.
- `uses`: doğrudan kullandıkları, tür ve adla. Yoksa boş liste (`[]`) yazılır.

Listeye yazılmayan bir bağlantıyı ChangeGuard bilemez. Kod yeni bir sistemi kullanmaya başlayınca bu dosya da aynı PR'da güncellenmelidir.

## PR'a otomatik yorum

Geliştirici PR açınca değişen SQL dosyalarının neyi etkilediği, puanı ve nedenleriyle PR'ın altına yazılır. Yeni commit gelince aynı yorum güncellenir. PR'ı durdurmaz, yalnızca bilgi verir.

1. **Ayrı makine hesabı:** Yalnızca `impact:read` izniyle açılır. Dal açabilen herkes CI dosyasını da değiştirebildiği için burada daha yetkili bir hesap kullanılmaz.
2. **Dosyalar:** `scripts/changeguard.sh` ve `scripts/changeguard.jq` aynı yere, `docs/examples/changeguard-pull-request-workflow.yml` ise `.github/workflows/changeguard-pull-request.yml` olarak kopyalanır.
3. **Ayarlar:** `CHANGEGUARD_URL` ve `CHANGEGUARD_PR_CLIENT_ID` değişken, `CHANGEGUARD_PR_CLIENT_SECRET` gizli değer olarak eklenir. Dosyadaki `DATABASE` yerine tabloların kataloğa alındığı ad yazılır.

**Neyi okur?** PostgreSQL dosyalarında tablo ve view silme, adını veya şemasını değiştirme; kolon silme, adını veya türünü değiştirme. SQL dosyası makineden çıkmaz, ChangeGuard'a yalnızca adlar gider. Entity Framework kullanan ekip, migration'ın SQL'ini de repoya eklemelidir: `dotnet ef migrations script <önceki> <yeni> --output dosya.sql`.

**Okuyamadığı komutu yorumda gösterir** ve sonuç zaten yüksek değilse riski "bilinmiyor" yapar. Örnek: çalışırken oluşturulan komut (`EXECUTE`), `DROP SCHEMA`, başka veritabanlarının yazımı.

**Herkese açık repoda** yalnızca puan ve sayılar yazılır, etkilenen servis ve ekiplerin adları yazılmaz. Yazılması için `CHANGEGUARD_SHOW_NAMES: "true"` eklenir.

Bakmadıkları: `NOT NULL` ve varsayılan değer gibi kurallar, fonksiyonlar, geri alma dosyaları (`*.down.sql`), silinen SQL dosyaları ve fork'tan gelen PR'lar.

## Bir değişikliğin etkisini sormak

`impact:read` izni olan makine, talep açmadan tablo ve kolon adıyla etkiyi sorar. PR yorumu bunu kendisi yapar. Başka bir programdan doğrudan da sorulabilir:

```json
POST /api/impact-checks
{
  "database": "shop",
  "tables": [
    { "schema": "public", "name": "Customers", "columns": [{ "name": "Fax", "kind": "Delete" }] }
  ]
}
```

- `database`, tabloların kataloğa alındığı addır ([Tabloları veritabanından almak](import.md)). Adlar büyük/küçük harf dahil veritabanındakiyle aynı olmalıdır.
- `kind`: `Delete`, `Rename` veya `ChangeType`. `columns` yazılmazsa bütün tablo değişiyor sayılır.
- `schema` yazılmazsa o adı taşıyan bütün tablolar sayılır.
- Cevapta `impact` risk, puan, nedenler ve etkilenenlerdir; `tables` ise tabloların katalogdaki karşılığıdır. Karşılığı boş olan tablo katalogda yoktur, bu yüzden risk `Unknown` olur.

Bu izin, etkilenen varlıkların ve ekiplerin adlarını okumaya yeter. Cevabı herkese açık bir yere yazmadan önce bunu düşünün.

## Betik

| Komut | Ne yapar? | Ne zaman hata verir? |
|---|---|---|
| `changeguard.sh sync [dosya]` | Dosyadaki her varlığı gönderir | Bir varlık reddedilirse (diğerleri yine gönderilir). Katalogda olmayan bağlantıda yalnızca uyarır |
| `changeguard.sh check <talep no>` | Onay durumunu sorar | Durum `Approved` değilse veya cevap alınamazsa |
| `changeguard.sh comment <veritabanı> [dosya...]` | SQL dosyalarının etkisini PR'a yorum olarak yazar | Etki hesaplanamazsa veya yorum yazılamazsa. Riskten dolayı hata vermez |

`bash`, `curl` ve `jq` gerekir. Adres `https` olmalıdır, çünkü gizli anahtar oraya gönderilir. Yalnızca yerel deneme için `CHANGEGUARD_ALLOW_HTTP=true` verilebilir.

## Sınırlar

- CI makinesi ChangeGuard'a ulaşabilmelidir. GitHub'ın makineleri yalnızca kendi bilgisayarında çalışan bir ChangeGuard'a ulaşamaz.
- `check`, talebin onaylandığını söyler. Yayınlanan kodun o talebe ait olduğunu denetlemez.
- CI dosyasını değiştirebilen biri `check` adımını silebilir. Bunu dal koruması ve kod incelemesi önler.
- Dosyadan silinen varlık katalogda kalır, onu Admin siler.
- Dosyada ad değişirse sistem yeni bir varlık açar. Önce Admin katalogdaki adı değiştirmelidir.
- GitHub, 60 gün hareket olmayan herkese açık repolarda gece çalışmasını durdurur.
