# Hazır yama dağıtımı (GitHub) — tasarım

Tarih: 2026-12-09 · Durum: onay bekliyor

## Amaç ve neden

Yayıncının kendi hazırladığı hazır yamalar (GTA 6, RDR2, Elden Ring…) bugün yalnız bilgisayarında GameTranslator
kurulu olanlarda çalışıyor; uygulama o programın yama klasörünü okuyor. İstenen: herkes **yalnız Oyun Çevirmen**
kullanarak bu yamaları alsın, tek tıkla güncellesin; yayıncı yeni yama ya da yeni sürüm koyunca herkese gitsin.

Yamalar yayıncıya aittir (kendisi hazırladı); dağıtım izni sorunu yoktur.

## Hedefler

- Yamalar GitHub'da ayrı bir depoda durur, uygulama oradan indirir.
- Uygulama açılınca ve birkaç saatte bir yama listesine bakar; yeni ya da güncellenen yamaları **kendiliğinden**
  indirir (oyun oynanırken indirmez, uygulama güncellemesindeki kuralla aynı).
- Hazır Yamalar sekmesinde: her yamanın adı, boyutu, durumu (Güncel / Güncelleme var / İndiriliyor %), ve
  **"Yamaları Tara ve Güncelle"** düğmesi.
- Altyazıdan oyun tanıma ve yama yükleme indirilen yamalarla aynen çalışır.
- Yayıncı için yama yayınlamak tek adım: dosyayı depodaki klasöre koyup göndermek.

## Hedef dışı

- Topluluk havuzu (oyuncuların bulduğu eksik satırların toplanması): ayrı iş, bu dağıtımın üstüne kurulacak.
- Yama düzenleme arayüzü, kullanıcıya özel yama, ücretli/gizli yama.

## Olmaması gerekenler

- GitHub API'si kullanılmaz (saatte 60 sorgu sınırı, az önce yaşandı); yalnız doğrudan indirme adresleri.
- Bozuk ya da yarım inen dosya yüklü yamanın yerine geçmez (SHA-256 doğrulanır, geçici dosyadan taşınır).
- Oyun sırasında indirme yok; boşta da gereksiz trafik yok (liste değişmediyse yama indirilmez).

## Yaklaşımlar

| Yol | Artı | Eksi |
|---|---|---|
| **A. GitHub deposu (seçildi)** | Ücretsiz, sınırsız indirme, sorgu sınırı yok, yayıncı alışkın | Herkese açık (tarayıcıdan da indirilebilir) |
| B. oyuncevirmen.com hostingi | Tam kontrol | 25 MB'lık yama çok indirilince kota/bant dolar |
| C. Cloudflare R2 | Hızlı, 10 GB ücretsiz | Yeni kurulum ve ayar gerekir |

Yayıncı A'yı seçti.

## Tasarım

### Depo: `ozzinvincible/oyuncevirmen-yamalar` (herkese açık)

```
yamalar/
  gta-6.json.gz
  red-dead-redemption-2.json.gz
  pool-gta-5.json.gz          ← ek satır havuzları da aynı yerde
  …
.github/workflows/yayinla.yml
```

Depoya gönderim (push) olunca iş akışı:
1. `yamalar/` klasöründeki her dosya için kimlik (dosya adı), başlık (dosyanın içindeki `title`), boyut, SHA-256
   hesaplanır → `katalog.json`.
2. `yamalar` etiketli tek bir GitHub sürümüne (release) tüm yamalar ve `katalog.json` yüklenir; değişmeyenler
   olduğu gibi kalır, silinen yama sürümden de silinir.

`katalog.json`:
```json
{ "bicim": 1, "guncelleme": "2026-12-09T14:00:00Z",
  "yamalar": [ { "id": "gta-6", "baslik": "Grand Theft Auto VI", "boyut": 25271152,
                 "sha256": "f64f…", "havuz": false } ] }
```

İndirme adresleri (sorgu sınırı yok):
`https://github.com/ozzinvincible/oyuncevirmen-yamalar/releases/download/yamalar/katalog.json` ve aynı yerde
`<id>.json.gz`.

### Uygulama

- **YamaDeposu servisi (yeni):** katalogu indirir, `%APPDATA%\OyunCevirmen\yamalar` klasöründeki dosyaların
  SHA-256'sıyla (ilk hesaplamadan sonra yanlarındaki küçük bir kayıt dosyasından) karşılaştırır; farklı ya da eksik
  olanları geçici dosyaya indirir, doğrular, yerine taşır. Katalogda artık olmayan, daha önce bizim indirdiğimiz
  yama silinir (kullanıcının kendi eklediği dosyaya dokunulmaz).
- **Ne zaman:** açılıştan 10 sn sonra, sonra her 6 saatte bir ve düğmeye basınca. Oyun sırasında (çeviri ya da PS5
  yayını açık) indirme bekletilir; düğmeye basılırsa yine de indirilir.
- **Bittiğinde:** yama listesi ve oyun tanıma dizini yenilenir; yüklü yama güncellendiyse yeniden yüklenir.
  Olaylara "Hazır yamalar güncellendi: GTA 6 (yeni sürüm), Elden Ring (yeni)" yazılır.
- **GameTranslator klasörü artık okunmaz.** Yayıncının kendi bilgisayarındaki yamalar zaten depoya taşınacağı için
  kayıp olmaz.
- **Hazır Yamalar sekmesi:** liste satırında durum etiketi; üstte "Yamaları Tara ve Güncelle" düğmesi ve
  "Son denetim: 5 dk önce · 9 yama · 1.104.597 satır" satırı.

### Yayıncının ilk kurulumu (Claude yapar, yayıncının onayıyla)

1. GitHub'da `oyuncevirmen-yamalar` deposunu açmak (herkese açık).
2. Bilgisayardaki 12 yama dosyasını (44 MB) depoya koymak, iş akışını eklemek, göndermek.
3. İlk sürümün oluştuğunu ve katalogun indirildiğini doğrulamak.

Sonraki yama yayınları: dosyayı `yamalar/` klasörüne koyup göndermek (ya da GitHub sitesinde "Add file → Upload").

## Kararlar (Claude'un, düzeltilebilir)

- Yamalar depoda dosya olarak durur, kullanıcılar ise sürümden (release) indirir: depo dosyası 100 MB'a kadar,
  sürüm dosyası 2 GB'a kadar olabilir; indirme adresleri sabit kalır.
- Tüm yamalar kendiliğinden iner (toplam 44 MB). Yalnız oynanan oyunun yamasını indirmek, altyazıdan oyun tanımayı
  bozardı (tanıma için yamanın bilgisayarda olması gerekir).
- Yeni yamada eski sürümler depoda geçmişte kalır; depo zamanla büyür ama kullanıcıyı etkilemez.

## Kurucuya bırakılanlar

- Kayıt dosyasının biçimi, iş akışında kullanılan araç (gh CLI ya da hazır bir eylem), arayüzdeki ince ayrıntılar.
