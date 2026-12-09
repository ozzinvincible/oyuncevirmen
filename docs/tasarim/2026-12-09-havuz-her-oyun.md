# Topluluk havuzu her oyuna: tasarım

Tarih: 2026-12-09. Kullanıcı yolu onayladı: "Evet, yaz".

## Amaç

Bugün topluluk havuzu yalnız depoda ana yaması olan oyunlar için satır topluyor. Ana yaması olmayan bir oyunu oynayan kişinin satırları havuza hiç gitmiyor.

Hedef, havuzu **bütün oyunlara** açmak. Böylece kullanıcılar oynadıkça kütüphane kendiliğinden genişler. Kullanıcının sözleriyle: "bu şekilde kütüphane genişleyecek".

Havuzun temeli oyunun doğru tanınması. Kullanıcı açıkça sordu: "oyunu %100 doğru tespit etmemiz gerekiyor, bunu nasıl sağlayacağız; PC'de daha kolay ama PS5'te nasıl olacak?"

### Hedefler

- **Resmî ad:** Oyunun kimliği tahminden değil, resmî kaynaktan okunsun.
  - PC'de mağazanın kendi kurulum kaydından: Steam, Epic, Xbox, GOG.
  - PS5'te konsolun ağ taramasına verdiği yanıttan.
- **Kesin tanınmayana katkı yok:** Kesin tanınmayan oyunun satırları havuza **gönderilmez**. Çeviri yine çalışır.
- **Aynı oyun, aynı havuz:** Bir oyunu PC'de ve PS5'te oynayanlar aynı havuzu besler, çünkü kimlik resmî addan üretilir.
- **Yaması olmayan oyuna havuz dosyası:** Gece çalışan iş akışı ana yaması olmayan oyun için de havuz dosyası açar. Uygulama bu dosyayı o oyunun yaması olarak seçer.
- **Tam yamaya geçiş:** Sonradan tam yama gelirse uygulama ona geçer, havuz dosyası da ek satır olarak yanında yüklenir.
- **PS5'e ek kazanç:** PS5'teki oyun tanınınca hazır yama kendiliğinden seçilir.

### Hedef olmayanlar

- **Sunucu değişikliği:** `site/` klasörüne dokunulmaz. `havuz.php`, `^[a-z0-9][a-z0-9-]{0,80}$` biçimindeki kimlikleri zaten kabul ediyor.
- **Şifreleme:** Ertelendi.
- **PSN hesabından "şu an oynanan" bilgisini okumak:** Ağ taraması yeterli değilse sonra düşünülür.
- **Mağaza kaydı olmayan PC oyunları:** Korsan kopyalar ve tek başına `.exe` dosyaları için tahmin yürütülmez.

### Başarısızlık sayılacak durumlar (anti-hedefler)

- **Yanlış eşleşme:** Yanlış bir oyunun satırlarının başka bir oyunun havuzuna girmesi. Bu, çöp satırdan daha kötü.
- **Uygulama olmayan pencereler:** Tarayıcı, video oynatıcı gibi oyun olmayan pencerelerden havuz dosyası açılması.
- **Gerileme:** Bugün çalışan yama seçiminin ya da havuz katkısının bozulması.

## Yaklaşım

### Mağaza kaydı ve konsol yanıtı (seçilen)

Ad, kurulum kaydından ve konsolun kendi yanıtından okunur. Kesindir, internet ya da hesap gerektirmez.

### Diğer yollar

- **`.exe` ürün adı (bugünkü yol):** Kesin değil. Bazı oyunlarda ürün adı "UnrealGame" ya da "Shipping" gibi genel bir değer. Bu yol yalnız yama seçiminde yedek olarak kalır, havuza katkıda kullanılmaz.
- **PSN hesap durumu (presence):** Kesin, ama Sony hesabı belirteci ve internet gerektirir. Gerekirse ikinci aşamada eklenir.

## Tasarım

### 1. Oyun kimliği (Core, yeni)

```csharp
record GameIdentity(string Id, string Title, string Source, string? StoreId)
```

- **`Source` değerleri:** `steam`, `epic`, `xbox`, `gog`, `ps5`.
- **Kimliğin üretilmesi (`Id`):** `GameIdentity.Slug(title)` ile, şu sırayla:
  1. `™ ® ©` atılır.
  2. Kesme işaretleri (`'` ve `’`) silinir. Örnek: "Assassin's" → "assassins".
  3. Küçük harfe çevrilir.
  4. Türkçe ve aksanlı harfler ASCII'ye indirilir.
  5. Harf ve rakam dışındaki her şey `-` olur; arka arkaya gelen `-` teke indirilir ve baştaki ile sondaki `-` kırpılır.
  6. Sonuç en çok 80 karaktere kesilir.
  7. Sonuç sunucunun kabul ettiği biçime uymuyorsa kimlik üretilmez (`null`).

### 2. PC: mağaza kaydı (Core, yeni `StoreManifests.Identify(string exePath)`)

Oyunun `.exe` yolundan yukarı doğru çıkılır. İlk eşleşen kaynak kullanılır:

| Kaynak | Nereden okunur | Ad | Mağaza kimliği |
|---|---|---|---|
| **Steam** | Yol `…\steamapps\common\<klasör>\…` ise, `…\steamapps\appmanifest_*.acf` dosyalarından `"installdir"` değeri `<klasör>` olanı | `"name"` | `"appid"` |
| **Epic** | `%ProgramData%\Epic\EpicGamesLauncher\Data\Manifests\*.item` (JSON); `InstallLocation` değeri `.exe` yolunun başı olanı | `DisplayName` | `AppName` |
| **Xbox** | Yukarı klasörlerde ilk `MicrosoftGame.config` | `ShellVisuals/@DefaultDisplayName`; `ms-resource:` ile başlıyorsa kaynak geçersiz sayılır | `Identity/@Name` |
| **GOG** | Yukarı klasörlerde `goggame-*.info` (JSON) | `name` | `gameId` |

- **Kaynak bulunamazsa:** Sonuç `null` olur ve satırlar havuza gönderilmez.
- **Önbellek:** Dosyalar oyun algılandığında bir kez okunur ve süreç numarasına göre önbelleğe alınır.

### 3. PS5: konsolun yanıtı

- **Yeni alan:** `DiscoveredConsole` kaydına `RunningAppId` eklenir (`running-app-titleid`). `RunningApp` (`running-app-name`) zaten okunuyor.
- **Ne zaman sorulur:** PS5 profili etkinken ve konsol eşleştirilmişken, eşleştirilmiş konsola 60 saniyede bir tek bir `Ps5Network.SearchAsync(…, directHost: Host)` sorgusu gönderilir. Yayın uygulamanın içinden de, başka bir Remote Play uygulamasından da yapılıyor olabilir; sorgu ikisinde de çalışır.
- **Ne zaman oyun sayılır:** Kimlik `PPSA` (PS5) ya da `CUSA` (PS4) ile başlıyor **ve** ad boş değilse, kimlik `GameIdentity(Slug(ad), ad, "ps5", titleid)` olur.
  - Ana ekran ve sistem uygulamaları (`NPXS…`) ya da boş yanıt oyun sayılmaz. O zaman havuza katkı yapılmaz.
- **Doğrulanacak:** PS5 açıkken bu alanların gerçekten geldiği doğrulanmalı. 2026-12-09'daki ilk denemede konsol yanıt vermedi; büyük olasılıkla kapalıydı. Alanlar gelmiyorsa PS5'te havuz katkısı kapalı kalır, PC'deki katkı çalışmaya devam eder.

### 4. Uygulama

- **Oyun kimliğinin tutulması:**
  - `GameDetector`, PC'de oyun algılanınca `StoreManifests.Identify` sonucunu `CurrentIdentity` olarak tutar.
  - PS5 yayınında 3. bölümdeki sonuç tutulur.
- **Yama seçimi:**
  - `AutoAttachPack`, kimlik varsa yama eşleştirmesinde önce `Identity.Title` adını dener, sonra bugünkü ürün adını ve profil adını.
  - **PS5:** PS5 profilinde oyun değişince, "Hazır yamayı kendiliğinden seç" ayarı açıksa yama yeni oyuna göre seçilir.
  - **Tam yamaya geçiş:** Profile bağlı yama bir havuz dosyasıysa (`pool-…`) ve aynı oyun için bir ana yama bulunursa, uygulama ana yamaya geçer.
- **Havuza katkı (`ReportToPool`):** Gönderilecek oyun kimliği şu sırayla belirlenir:
  1. Depodan gelen bir yama yüklüyse onun kimliği kullanılır; `pool-` öneki atılır. Bugünkü davranış böylece korunur; örneğin `gta-6` kimliği Steam adından türetilemez.
  2. Yama yoksa `CurrentIdentity.Id` kullanılır.
  3. İkisi de yoksa satır gönderilmez.
  - Bugünkü "uzaktaki yama havuz olmamalı" koşulu kaldırılır.
- **`PoolQueue`, `PoolReporter` ve sunucu:** Değişmez.

### 5. Gece çalışan iş akışı (`oyuncevirmen-yamalar/araclar/havuz.py`)

- **Ana yaması olmayan oyunlar:** Bugün `gid in catalog` koşulu bu oyunların satırlarını atlıyor. Bundan sonra bu satırlar da çevrilir ve `yamalar/pool-<gid>.json.gz` dosyası açılır ya da büyütülür.
  - Böyle bir oyunda yalnız havuz dosyasında zaten olan satırlar atlanır.
- **Başlık:** Önce `araclar/oyun-adlari.json` dosyasına bakılır (elle düzeltilebilir kimlik → ad sözlüğü). Orada yoksa kimlikten üretilir: `-` boşluk olur ve her kelimenin ilk harfi büyütülür.
  - Uygulamanın eşleştirmesi noktalamayı yok saydığı için "Assassins Creed…" başlığı yine doğru oyunla eşleşir.
  - Havuz dosyasının başlığı `"<Ad> (ek satırlar)"` biçimiyle devam eder.
- **Hiçbir satır kaybolmaz:** İmleç bugünkü gibi yalnız işlenen satırlar kadar ilerler.

### 6. Sınamalar

- **`Slug`:**
  - "Assassin's Creed® Black Flag Resynced" → `assassins-creed-black-flag-resynced`
  - "ELDEN RING™" → `elden-ring`
  - "Marvel’s Spider-Man 2" → `marvels-spider-man-2`
  - Boş ya da yalnız simgeden oluşan ad → `null`
- **Mağaza kayıtları:** Steam `.acf`, Epic `.item`, Xbox `MicrosoftGame.config` ve GOG `.info` için ayrı ayrı küçük örnek dosyalarla:
  - Doğru ad ve kimlik okunur.
  - Kayıt olmayan bir yolda sonuç `null` olur.
  - `ms-resource:` adı geçersiz sayılır.
- **PS5 yanıtı:**
  - `running-app-titleid: PPSA01234` ve ad içeren bir yanıt doğru ayrıştırılır.
  - `NPXS…` kimliği oyun sayılmaz.
- **Kimlik seçimi:** `ReportToPool` sırası:
  - Yama yüklüyse onun kimliği kullanılır.
  - Yama yoksa oyun kimliği kullanılır.
  - İkisi de yoksa satır gönderilmez.
- **`havuz.py`:** Python sınaması:
  - Ana yaması olmayan bir oyunun satırları yeni bir `pool-<gid>` dosyası açar; başlık `oyun-adlari.json`'dan ya da kimlikten gelir.
  - Ana yaması olan oyunlarda davranış değişmez.

## Kurucuya kalanlar

- Sınıfların içi.
- `.acf` ayrıştırması (basit anahtar-değer okuma yeterli).
- Günlük mesajları.
- PS5 sorgu aralığı: 60 saniye; yayın yokken sorgu yapılmaz.
