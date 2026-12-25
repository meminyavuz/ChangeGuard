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

## Betik

| Komut | Ne yapar? | Ne zaman hata verir? |
|---|---|---|
| `changeguard.sh sync [dosya]` | Dosyadaki her varlığı gönderir | Bir varlık reddedilirse (diğerleri yine gönderilir). Katalogda olmayan bağlantıda yalnızca uyarır |
| `changeguard.sh check <talep no>` | Onay durumunu sorar | Durum `Approved` değilse veya cevap alınamazsa |

`bash`, `curl` ve `jq` gerekir. Adres `https` olmalıdır, çünkü gizli anahtar oraya gönderilir. Yalnızca yerel deneme için `CHANGEGUARD_ALLOW_HTTP=true` verilebilir.

## Sınırlar

- CI makinesi ChangeGuard'a ulaşabilmelidir. GitHub'ın makineleri yalnızca kendi bilgisayarında çalışan bir ChangeGuard'a ulaşamaz.
- `check`, talebin onaylandığını söyler. Yayınlanan kodun o talebe ait olduğunu denetlemez.
- CI dosyasını değiştirebilen biri `check` adımını silebilir. Bunu dal koruması ve kod incelemesi önler.
- Dosyadan silinen varlık katalogda kalır, onu Admin siler.
- Dosyada ad değişirse sistem yeni bir varlık açar. Önce Admin katalogdaki adı değiştirmelidir.
- GitHub, 60 gün hareket olmayan herkese açık repolarda gece çalışmasını durdurur.
