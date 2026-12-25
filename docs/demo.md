# Örnek veriyle deneme

Ayşe, mağaza veritabanında üç değişiklik yapmak istiyor. Hangisi güvenli, hangisi riskli, hangisi belirsiz?

## Hazırlık

Servisler açıkken iki hesap gerekir: Admin ve ikinci bir kullanıcı. Betik ikisinin şifresini sorar ve ikinciyi Onaylayıcı yapar.

```powershell
powershell -ExecutionPolicy Bypass -File scripts/add-sample-data.ps1
```

Betik `magaza` veritabanının tablolarını, kolonlarını ve hangi servisin hangi kolonu kullandığını ekler. Hepsi uydurma veridir. Tekrar çalışabilir, var olanı ikinci kez eklemez.

## 1. Kim neyi kullanıyor?

**Katalog → `magaza.Customers`**. Her kolonun yanında onu kullananlar yazar. `Fax` kolonunun bilinen kullananı yoktur.

`Sipariş servisi` sayfasında **Satış ekibini takip et** düğmesine bas. Gelecek bildirimi 4. bölümde göreceksin.

## 2. Üç değişikliği dene

Admin ile **Yeni talep** aç, tabloyu ekle, **Kolon seç** ile kolonu işaretle ve kaydet.

| Tablo | Değişiklik | Beklenen sonuç | Neden |
|---|---|---|---|
| `magaza.Customers` | `Fax` silinsin | 0/100, düşük | Bilinen kullanan yok |
| `magaza.Orders` | `Note` silinsin | 45/100, orta | `Destek paneli` hangi kolonları kullandığını belli etmiyor (`SELECT *` gibi) |
| `magaza.Customers` | `Email` adı `EmailAddress` olsun | 85/100, yüksek | 5 varlık ve 4 ekip etkileniyor |

Kataloğa kendin bir şey eklediysen sayılar farklı olabilir.

`Email` için etki haritasına bak: `Sipariş servisi` ve fatura view'ı doğrudan, `Mobil uygulama`, `Kargo servisi` ve `Fatura raporu` onların üzerinden etkilenir. `Kampanya servisi` aynı tabloyu kullandığı hâlde listede yoktur, çünkü `Email` okumaz.

## 3. Onay

1. Talepte **Onaya gönder**, sonra **Onayı başlat**.
2. Admin kendi talebine karar veremez. İkinci kullanıcıyla giriş yapıp **Onayla**.
3. `Fax` talebi bir onayla tamamlanır. `Email` talebi beklemeye devam eder, çünkü yüksek risk iki farklı kişi ister. Tamamlamak için üçüncü bir hesap aç ve **Kullanıcılar** sayfasından Onaylayıcı yap. Yerelde kayıt kodu http://localhost:8025 adresine düşer.

## 4. Sonrası

- **Bildirimler:** Satış ekibini takip eden kullanıcı, `Email` talebinin onayı başlayınca haber alır.
- **Denetim kayıtları** (Admin): Talebi kimin gönderdiği ve kimin onayladığı yazar.

GitHub PR yorumu bu denemede yoktur, çünkü GitHub'ın makineleri kendi bilgisayarındaki ChangeGuard'a ulaşamaz. Kurulumu [ci.md](ci.md) içindedir.
