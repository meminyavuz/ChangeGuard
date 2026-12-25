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

## Hangi servis hangi kolonu kullanıyor?

Tablolar alındıktan sonra, **Servislerin sorguları** bölümünden. PostgreSQL'in `pg_stat_statements` eklentisi çalışan sorguları sayar; ikinci betik (`src/Web/src/postgres-queries.sql`) oradan kullanıcı, tablo ve kolon adlarını çıkarır. **Sorguların kendisi dosyaya yazılmaz.**

1. **Eklenti açık olmalı:** `shared_preload_libraries = 'pg_stat_statements'` ayarı (sunucu yeniden başlar), sonra o veritabanında `CREATE EXTENSION pg_stat_statements;`. Birçok bulut veritabanında hazır gelir.
2. **Yetki:** Betiği çalıştıran kullanıcıya `GRANT pg_read_all_stats TO ...`. Yetkisi yoksa sorgular gizlenir ve ChangeGuard dosyayı kabul etmez.
3. **Çalıştır** (PostgreSQL 14 ve üstü):

   ```
   psql -XAtq -h SUNUCU -U KULLANICI -d VERITABANI -f changeguard-queries.sql -o queries.json
   ```

4. **Yükle ve eşle:** Her veritabanı kullanıcısı için hangi servis olduğu bir kez seçilir. Yönetici gibi servis olmayanlar "Servis değil" diye işaretlenir. Karar verilmemiş kullanıcı varken kaydedilmez, yoksa onun kullandığı kolon boşta görünürdü.

Görülmeyen kullanım silinmez, "son görülme" tarihi eski kalır. Dosyayı ayda bir yenilemek iyidir.

## Sınırlar

- **"Bilinen kullanan yok", "kesin silinebilir" demek değildir.** Kaydın kapsadığı sürede çalışmayan işler, dosya aktarımları ve eklentinin yer açmak için attığı sorgular görünmez.
- Servislerin veritabanına ayrı kullanıcılarla bağlanması gerekir. Aynı kullanıcıyı paylaşıyorlarsa hangisinin sorduğu anlaşılmaz.
- Sorguda geçen her ad sayılır. Bu yüzden bazen kullanılmayan bir kolon kullanılıyor görünür, tersi olmasın diye.
- `SELECT *`, kolon adı yazmayan `INSERT` ve satırın tamamını okuyan sorgularda kolonlar "Belirsiz" olur. `SELECT c FROM tablo c` gibi yalnızca takma adla okunan satır fark edilmez.
- Fonksiyonların, trigger'ların ve prosedürlerin içindeki sorgular bulunmaz.
- Bir view satırları sayıyorsa veya satırın tamamını okuyorsa hangi kolonları kullandığı "bilinmiyor" olarak gösterilir.
- Şimdilik yalnızca PostgreSQL. Aynı biçimde JSON yazan bir betikle başka veritabanları da eklenebilir.
