# Oyun Çevirmen

İngilizce oyunlardaki yazıları ekrandan okuyup Türkçesini anında yazıların üstüne basan **ücretsiz** Windows uygulaması.
Bilgisayar oyunlarında ve (PS Remote Play / yakalama kartı üzerinden) PlayStation 5'te çalışır.

<p align="center">
  <a href="https://github.com/ozzinvincible/oyuncevirmen/releases/latest/download/OyunCevirmen-win-Setup.exe">
    <img src="https://img.shields.io/badge/%E2%AC%87%20%C4%B0ndir-Oyun%20%C3%87evirmen%20(Windows)-2FD3A8?style=for-the-badge" alt="İndir">
  </a>
  <br>
  <sub>Windows 10 / 11 • 64 bit • <a href="https://github.com/ozzinvincible/oyuncevirmen/releases/latest">tüm sürümler ve değişiklikler</a></sub>
  <br><br>
  🌐 <b><a href="https://oyuncevirmen.com">oyuncevirmen.com</a></b>
</p>

![Oyun Çevirmen ana ekranı](docs/img/uygulama-canli.webp)

<p align="center">
  <a href="https://oyuncevirmen.com/#video"><img src="docs/img/tanitim-kapak.webp" width="640" alt="Tanıtım videosunu izle"></a>
  <br>
  <sub>▶️ <a href="https://oyuncevirmen.com/#video">34 saniyelik tanıtım videosunu izle</a> · <a href="docs/video/tanitim.mp4">MP4 indir</a></sub>
</p>

> ### 🎙️ Türkçe altyazı yetmedi mi? O zaman sizin için **bedava Türkçe dublaj!**
> Kapışma kızıştı, diyalog akıp gidiyor, altyazıya bakacak vaktin yok mu? Tek tuşla dublajı aç; karakterler
> Türkçe konuşsun, sen gözünü oyundan ayırma. Altyazıyla birlikte ya da tek başına, okumaya üşenenlere özel. 😄

### Oyunda nasıl görünür?

| Oyunun kendi hâli | Oyun Çevirmen ile |
|---|---|
| ![İngilizce oyun ekranı](docs/img/oyun-en.webp) | ![Aynı ekran Türkçe](docs/img/oyun-tr.webp) |

### Ekranlar

| Altyazı stilleri | İkinci ekran |
|---|---|
| ![Altyazı stilleri](docs/img/altyazi-stilleri.webp) | ![İkinci ekran](docs/img/ikinci-ekran.webp) |
| **PS5 bölümü** | **PS5 rehberi** |
| ![PS5 bölümü](docs/img/ps5-bolumu.webp) | ![PS5 rehberi](docs/img/ps5-rehber.webp) |

**Temalar:** uygulama siyah, beyaz, GTA 6, Cyberpunk ve CoD MW4 temalarıyla gelir.

| | | | | |
|---|---|---|---|---|
| ![Siyah](docs/img/tema-siyah.webp) | ![Beyaz](docs/img/tema-beyaz.webp) | ![GTA 6](docs/img/tema-gta6.webp) | ![Cyberpunk](docs/img/tema-cyberpunk.webp) | ![CoD MW4](docs/img/tema-codmw4.webp) |

## Nasıl kurulur?

1. Yukarıdaki **İndir** düğmesine bas ya da [Sürümler sayfasındaki](https://github.com/ozzinvincible/oyuncevirmen/releases/latest)
   **Assets** bölümünden `OyunCevirmen-win-Setup.exe` dosyasını indir. Dosya doğrudan bu açık kaynak depodan derlenir.
2. Dosyayı çalıştır. Windows "Windows bilgisayarınızı korudu" uyarısı gösterirse **Ek bilgi → Yine de çalıştır**'a
   bas (uygulama dijital imzalı olmadığı için çıkan olağan bir uyarıdır).
3. Kurulum birkaç saniye sürer; masaüstüne kısayol eklenir ve uygulama açılır.
4. İlk açılışta **kurulum sihirbazı** her adımı tek tek anlatır: çeviri modelini indirir ve oyunda kullanacağın
   kısayolları gösterir.

Yeni sürümler çıktıkça uygulama kendini otomatik günceller.

![Kurulum sihirbazı](docs/img/sihirbaz.png)

## Özellikler

- **Canlı görüntüde alan seçimi:** Oyunun görüntüsü (PS Remote Play, chiaki-ng, ekran) uygulamanın içinde canlı
  görünür; okunacak alanı orada sürükleyerek çizer, taşır, boyutlandırırsın. Oyun tam ekranda kalabilir.
- **Altyazıyı başka ekranda oku:** Türkçe altyazı ayrı bir pencerede de gösterilebilir. Ekran haritasında kutuyu
  ikinci monitöre ya da kasa içindeki küçük ekrana (ör. Lian Li) sürükleyip bırakırsın; oyunu ana monitörde oynarken
  altyazıyı oradan okursun.
- **Kısayollar:** <kbd>Ctrl</kbd>+<kbd>F9</kbd> altyazı alanını seçer, <kbd>F10</kbd> canlı altyazıyı başlatır,
  <kbd>F9</kbd> tüm ekranı bir kez çevirir, <kbd>Ctrl</kbd>+<kbd>F10</kbd> ekranı sürekli çevirir (menüler, envanter,
  görevler değiştikçe).
- **Bilgisayarında çalışan çeviri:**
  - Ana motor: ekran kartında çalışan yerel çeviri modeli (OPUS-MT, DirectML). İnternetsiz, sınırsız, bir altyazıyı
    yaklaşık 0,2 saniyede çevirir. NVIDIA, AMD ve Intel kartlarda çalışır.
  - Yedek: ücretsiz internet çevirisi (MyMemory). Model hazır olana kadar ya da ana motor çeviremezse devreye girer.
  - İstersen Google Gemini, MyMemory ya da OpenAI uyumlu yerel sunucular (LM Studio vb.) da seçilebilir.
- **Türkçe dublaj:** Ana sayfadaki düğmeyle Türkçe seslendirme açılır; karakterler Türkçe konuşur. Kurulumu uygulama
  adım adım gösterir.
- **Altyazı görünümü:** boyut, renk, yazı tipi, kontur, gölge, konum ve hazır stiller; oyundan çıkmadan
  kısayollarla büyütüp küçültme.
- **Akıllı okuma:**
  - Windows OCR ya da ekran kartında çalışan PaddleOCR.
  - Zaten Türkçe olan yazılar çevrilmez.
  - Çeviri belleği aynı yazıyı tekrar çevirmez; OCR küçük farklarla okusa da hatırlar.
- **Oyun profilleri:** Oyunun bağlamı, terim sözlüğü ve okuma bölgesi profilde saklanır. Hazır çeviri paketleri
  yüklenebilir; oyun altyazıdan tanınır ve uygun yama kendiliğinden kullanılır.
- **PS5:**
  - Uygulamanın içinden bağlanır: Sony'nin giriş sayfası uygulamada açılır, PS5 ekranındaki 8 haneli kodla bir kez
    eşleştirilir, "Görüntüyü aktar" ile ikinci PSN hesabının görüntüsü canlı önizlemeye ve okumaya gelir. Ayrı bir
    program açmak gerekmez; konsol uykudaysa uyandırılır.
  - **İkinci hesap şart:** PS5'e ücretsiz ikinci bir PSN hesabı ekleyip uygulamada onunla giriş yapılır; TV'de
    oynadığın kendi hesabınla altyazı çalışmaz. Şifren yalnız Sony'nin gerçek sitesine (sony.com) gider; Oyun
    Çevirmen görmez, saklamaz. Giriş penceresinin adres çubuğu sayfanın Sony'ye ait olduğunu yeşil işaretle gösterir.
  - İstenirse PS Remote Play / chiaki-ng penceresini de kaynak yapar.
  - Çeviriyi telefon, tablet ya da TV tarayıcısında ikinci ekranda gösterir (QR kodla açılır); OBS kaynağı da var.
  - ATEM gibi donanım karıştırıcılar için yeşil zeminli keyer çıkışı verir.
- **Parsec ve yayın:** Çeviri katmanı Parsec'te ve yayın yazılımlarında görünür.
- **Güncelleme:** GitHub Releases üzerinden otomatik (Velopack).

## Geliştirici

Oyun Çevirmen, oyun delisi **Ozzinvincible** tarafından ücretsiz sunulmaktadır.
Beğendiysen [Instagram'dan takip et](https://www.instagram.com/ozzinvincible/); önerilerini uygulamadaki
**Hakkında → Öneri kutusu**na yazabilirsin.

Daha fazlası:

- Tanıtım sitesi: [oyuncevirmen.com](https://oyuncevirmen.com)
- Adım adım kullanıcı rehberi: [`docs/rehber.html`](docs/rehber.html). Uygulamanın içinde **Kurulum Rehberi**
  sekmesi de var.
- Yayınlama, güncelleme ve hesap sistemi kurulumu: [`docs/YAYINCI.md`](docs/YAYINCI.md).

## Kaynaktan derleme

Gereken: Windows 10/11 ve [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build OyunCevirmen.slnx
dotnet test tests/OyunCevirmen.Tests
dotnet run --project src/OyunCevirmen.App
```

Dağıtım paketi (kurulum dosyası + taşınabilir zip) üretmek için:

```powershell
.\installer\Paketle.ps1 -Version 1.0.0
```

Geliştirici komutları (`OyunCevirmen.exe` ile):

| Komut | Ne yapar? |
|---|---|
| `--selftest --image ekran.png [--paddle] [--engine mymemory\|gemini\|local] --out sonuc.txt` | Görüntüyü okur, gruplar, çevirir ve sonucu dosyaya yazar. |
| `--authtest http://127.0.0.1:PORT --out sonuc.txt` | Hesap akışlarını yerel sahte bir Supabase sunucusuna karşı dener. |
| `--uishot klasör [--overlay ekran.png]` | Yalnızca Debug derlemesinde: her sekmenin ve katmanın PNG görüntüsünü üretir. |

## Proje yapısı

```
src/OyunCevirmen.Core    Platformdan bağımsız çekirdek: OCR temizleme, gruplama, altyazı sabitleyici,
                         çeviri motorları, önbellek, paketler, ikinci ekran sunucusu
src/OyunCevirmen.App     WPF uygulaması: yakalama, OCR, katman, ayarlar, kısayollar, hesap, güncelleme
tests/OyunCevirmen.Tests Çekirdek birim testleri
docs/                    Kullanıcı rehberi (rehber.html), yayıncı rehberi (YAYINCI.md), ekran görüntüleri
site/                    oyuncevirmen.com tanıtım sitesi (statik HTML/CSS/JS)
installer/Paketle.ps1    Yayımlama + Velopack paketleme
sunucu/sayac/            Ana ekrandaki "şu an kaç kişi kullanıyor" sayacının Cloudflare Worker sunucusu
.github/workflows/       Etiket itilince otomatik sürüm yayınlama
```

## Code signing policy / Kod imzalama politikası

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org)

Windows kurulum dosyası ve uygulama, yalnızca bu depodaki kaynak koddan GitHub Actions ile otomatik derlenen
sürümler için imzalanır. Her imzalama isteği elle onaylanır.

- **Committers and reviewers / Geliştirici ve gözden geçiren:** [ozzinvincible](https://github.com/ozzinvincible)
- **Approvers / İmza onaylayan:** [ozzinvincible](https://github.com/ozzinvincible)

**Privacy / Gizlilik:** [Privacy policy / Gizlilik politikası](https://oyuncevirmen.com/gizlilik.html). Uygulama
hesap girişi (Supabase), anonim kullanıcı sayacı ve yalnızca kullanıcı seçerse çevrimiçi çeviri ve Türkçe dublaj
hizmetleri için ağa bağlanır; hazır yamaları indirir ve kullanıcı izin verirse yamada olmayan İngilizce
satırları oyun adıyla birlikte ortak yama havuzuna gönderir (ad, hesap ve IP bilgisi gönderilmez; ayarlardan
kapatılır). Ekran görüntüleri bilgisayardan çıkmaz. Hangi bilginin nereye gittiği politikada yazılıdır.

## Lisans

Oyun Çevirmen, **GNU Affero Genel Kamu Lisansı 3.0** (AGPL-3.0) ile dağıtılır; tam metin [LICENSE](LICENSE) dosyasında.
Uygulamayı değiştirip dağıtan ya da ağ üzerinden hizmet olarak sunan herkes kaynak kodunu da aynı lisansla
paylaşmak zorundadır.

### Tanıtım videosu

`tanitim/` klasöründeki video [HyperFrames](https://hyperframes.heygen.com) ile yapıldı. Seslendirme ElevenLabs ile üretildi.
Kullanılan ses efektlerinden "Pop, High, A (H1).wav" InspectorJ'nin eseridir; [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) lisanslıdır ([kaynak](https://freesound.org/people/InspectorJ/sounds/411642)).
Diğer efektler CC0'dır.

### Üçüncü taraf kod

- **chiaki-ng** (AGPL-3.0, https://github.com/chiaki-ng/chiaki-ng): PS5 Uzaktan Oynatma eşleştirmesi ve keşfi
  (`src/OyunCevirmen.Core/RemotePlay/RpCrypt.cs`, `Ps5Network.cs`) chiaki-ng'nin `regist.c`, `rpcrypt.c` ve
  `discovery.c` dosyalarından C#'a taşınmıştır. Görüntü aktarımı için chiaki-ng'nin değiştirilmemiş Windows
  sürümü (v1.10.1) ilk kullanımda GitHub sürümlerinden indirilip ayrı süreç olarak çalıştırılır; kaynak kodu
  yukarıdaki depodadır.
- PSN girişi Sony'nin kendi giriş sayfasıyla, Remote Play uygulamasının herkese açık OAuth istemcisi üzerinden yapılır.
  Oyun Çevirmen, Sony Interactive Entertainment ile bağlantılı değildir; "PlayStation" ve "PS5" Sony'nin markalarıdır.
