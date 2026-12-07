# Oyun Çevirmen

İngilizce oyunlardaki yazıları ekrandan okuyup Türkçesini anında yazıların üstüne basan **ücretsiz** Windows uygulaması.
Bilgisayar oyunlarında ve (PS Remote Play / yakalama kartı üzerinden) PlayStation 5'te çalışır.

<p align="center">
  <a href="https://github.com/ozzinvincible/oyuncevirmen/releases/latest/download/OyunCevirmen-win-Setup.exe">
    <img src="https://img.shields.io/badge/%E2%AC%87%20%C4%B0ndir-Oyun%20%C3%87evirmen%20(Windows)-2FD3A8?style=for-the-badge" alt="İndir">
  </a>
  <br>
  <sub>Windows 10 / 11 • 64 bit • <a href="https://github.com/ozzinvincible/oyuncevirmen/releases/latest">tüm sürümler ve değişiklikler</a></sub>
</p>

![Oyun ekranında çeviriler](docs/img/katman.jpg)

## Nasıl kurulur?

1. Yukarıdaki **İndir** düğmesine bas; `OyunCevirmen-win-Setup.exe` iner.
2. Dosyayı çalıştır. Windows "Windows bilgisayarınızı korudu" uyarısı gösterirse **Ek bilgi → Yine de çalıştır**'a
   bas (uygulama dijital imzalı olmadığı için çıkan olağan bir uyarıdır).
3. Kurulum birkaç saniye sürer; masaüstüne kısayol eklenir ve uygulama açılır.
4. İlk açılışta **kurulum sihirbazı** her adımı tek tek anlatır: çeviri modelini indirir, istersen yedek motoru
   (Ollama) kurar ve oyunda kullanacağın kısayolları gösterir.

Yeni sürümler çıktıkça uygulama kendini otomatik günceller.

![Kurulum sihirbazı](docs/img/sihirbaz.png)

## Özellikler

- **Kısayollar:** <kbd>Ctrl</kbd>+<kbd>F9</kbd> altyazı alanını seçer, <kbd>F10</kbd> canlı altyazıyı başlatır,
  <kbd>F9</kbd> tüm ekranı bir kez çevirir, <kbd>Ctrl</kbd>+<kbd>F10</kbd> ekranı sürekli çevirir (menüler, envanter,
  görevler değiştikçe).
- **Bilgisayarında çalışan çeviri:**
  - Ana motor: ekran kartında çalışan yerel çeviri modeli (OPUS-MT, DirectML). İnternetsiz, sınırsız, bir altyazıyı
    yaklaşık 0,2 saniyede çevirir. NVIDIA, AMD ve Intel kartlarda çalışır.
  - Yedek motor: Ollama (yerel yapay zekâ). Ana motor çeviremezse kendiliğinden devreye girer.
  - İstersen Google Gemini, MyMemory ya da OpenAI uyumlu yerel sunucular (LM Studio vb.) da seçilebilir.
- **Altyazı görünümü:** boyut, renk, yazı tipi, kontur, gölge, konum ve hazır stiller; oyundan çıkmadan
  kısayollarla büyütüp küçültme.
- **Akıllı okuma:**
  - Windows OCR ya da ekran kartında çalışan PaddleOCR.
  - Zaten Türkçe olan yazılar çevrilmez.
  - Çeviri belleği aynı yazıyı tekrar çevirmez; OCR küçük farklarla okusa da hatırlar.
- **Oyun profilleri:** Oyunun bağlamı, terim sözlüğü ve okuma bölgesi profilde saklanır. Hazır çeviri paketleri
  yüklenebilir (GameTranslator paket biçimi dahil).
- **PS5:**
  - Remote Play penceresini bulur.
  - Çeviriyi telefon, tablet ya da TV tarayıcısında ikinci ekranda gösterir (QR kodla açılır); OBS kaynağı da var.
  - ATEM gibi donanım karıştırıcılar için yeşil zeminli keyer çıkışı verir.
- **Parsec ve yayın:** Çeviri katmanı Parsec'te ve yayın yazılımlarında görünür.
- **Güncelleme:** GitHub Releases üzerinden otomatik (Velopack).

## Geliştirici

Oyun Çevirmen, oyun delisi **Ozzinvincible** tarafından ücretsiz sunulmaktadır.
Beğendiysen [Instagram'dan takip et](https://www.instagram.com/degisikadam/); önerilerini uygulamadaki
**Hakkında → Öneri kutusu**na yazabilirsin.

Daha fazlası:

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
| `--selftest --image ekran.png [--paddle] [--engine mymemory\|gemini\|ollama] --out sonuc.txt` | Görüntüyü okur, gruplar, çevirir ve sonucu dosyaya yazar. |
| `--authtest http://127.0.0.1:PORT --out sonuc.txt` | Hesap akışlarını yerel sahte bir Supabase sunucusuna karşı dener. |
| `--uishot klasör [--overlay ekran.png]` | Yalnızca Debug derlemesinde: her sekmenin ve katmanın PNG görüntüsünü üretir. |

## Proje yapısı

```
src/OyunCevirmen.Core    Platformdan bağımsız çekirdek: OCR temizleme, gruplama, altyazı sabitleyici,
                         çeviri motorları, önbellek, paketler, ikinci ekran sunucusu
src/OyunCevirmen.App     WPF uygulaması: yakalama, OCR, katman, ayarlar, kısayollar, hesap, güncelleme
tests/OyunCevirmen.Tests Çekirdek birim testleri
docs/                    Kullanıcı rehberi (rehber.html) ve yayıncı rehberi (YAYINCI.md)
installer/Paketle.ps1    Yayımlama + Velopack paketleme
.github/workflows/       Etiket itilince otomatik sürüm yayınlama
```

## Lisans

Henüz belirlenmedi.
