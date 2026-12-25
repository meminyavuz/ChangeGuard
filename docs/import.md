# Tabloları veritabanından almak

Tablolar, view'lar, kolonlar ve foreign key'ler elle girilmez. Bir SQL betiği veritabanının yapısını dosyaya yazar, Admin bu dosyayı kataloğa yükler.

## Adımlar

1. **Betiği indir:** Arayüzde **Katalog → Veritabanından al** sayfasından (`src/Web/src/postgres-schema.sql`).
2. **Kendi veritabanında çalıştır.** `psql` ve PostgreSQL 12 veya üstü gerekir. Veritabanına bağlanabilen herhangi bir kullanıcı yeter, tabloları okuma yetkisi gerekmez.

   ```
   psql -XAtq -h SUNUCU -U KULLANICI -d VERITABANI -f changeguard-schema.sql -o schema.json
   ```

3. **`schema.json` dosyasını yükle.** Önce ne olacağı gösterilir, kaydedene kadar hiçbir şey değişmez.
4. **Sorumlu ekipleri yaz:** Bir şemanın hepsine tek ekip verilir, istenen tabloya ayrıca başka ekip yazılır.

Betik yalnızca adları okur: verilere dokunmaz, hiçbir şeyi değiştirmez. Veritabanı şifresi ChangeGuard'a gelmez.

## Sonraki yüklemeler

- Yalnızca farklar kaydedilir. Ekibi ve katalogdaki adı değiştirmez.
- Artık veritabanında olmayan tablo silinmez, yalnızca gösterilir. Silmeye Admin karar verir.
- Veritabanının katalogdaki adı her seferinde aynı olmalıdır, yoksa bütün tablolar ikinci kez eklenir.
- Elle eklenen bağlantılara dokunmaz.

## Sınırlar

- **Servislerin kullandığı kolonlar burada görünmez.** Yalnızca foreign key ve view'lar bilinir. "Bilinen kullanan yok", "silinebilir" demek değildir.
- Fonksiyonların, trigger'ların ve prosedürlerin içindeki sorgular bulunmaz.
- Bir view satırları sayıyorsa veya satırın tamamını okuyorsa hangi kolonları kullandığı "bilinmiyor" olarak gösterilir.
- Şimdilik yalnızca PostgreSQL. Aynı biçimde JSON yazan bir betikle başka veritabanları da eklenebilir.
