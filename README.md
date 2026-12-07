# Oyun Çevirmen

İngilizce oyunlardaki yazıları ekrandan okuyup Türkçesini anında yazıların üstüne basan Windows uygulaması.
Bilgisayar oyunlarında ve (PS Remote Play / yakalama kartı üzerinden) PlayStation 5'te çalışır.

![Oyun ekranında çeviriler](docs/img/katman.jpg)

## Özellikler

- **Kısayollar:** <kbd>F9</kbd> tüm ekranı çevirir, <kbd>F10</kbd> canlı altyazı başlatır,
  <kbd>Ctrl</kbd>+<kbd>F10</kbd> canlı tam ekran çeviri yapar.
- **Ekrandan okuma:**
  - Windows OCR ya da ekran kartında çalışan PaddleOCR (ONNX Runtime + DirectML).
  - İsterseniz Gemini görsel mod; görüntü doğrudan yapay zekâya gönderilir.
- **Çeviri motorları:**
  - Google Gemini: bağlamı anlar, oyun dilinde çevirir.
  - Ollama: NVIDIA ekran kartında, internetsiz ve ücretsiz.
  - MyMemory: anahtarsız ve ücretsiz.
  - OpenAI uyumlu yerel sunucular: LM Studio vb.
- **Melez mod:** Önce hızlı çeviri görünür, kaliteli çeviri gelince yerine geçer. Yedek motor ve kalıcı önbellek
  de var.
- **Oyun profilleri:** Oyunun bağlamı, terim sözlüğü ve okuma bölgesi profilde saklanır. Hazır çeviri paketleri
  yüklenebilir (GameTranslator paket biçimi dahil).
- **PS5:**
  - Remote Play penceresini bulur.
  - Çeviriyi telefon, tablet ya da TV tarayıcısında ikinci ekranda gösterir (QR kodla açılır); OBS kaynağı da var.
  - ATEM gibi donanım karıştırıcılar için yeşil zeminli keyer çıkışı verir.
- **Hesap:** E-posta ya da Google ile giriş (Supabase). Kayıtsız 30 dakikalık deneme.
- **Güncelleme:** GitHub Releases üzerinden otomatik (Velopack).
- **Kurulum Rehberi sekmesi:** Eksikleri bulan sistem kontrolü ve tek tıkla düzeltme düğmeleri.

## İndirme ve kurulum

Son sürüm: **Releases** sayfasındaki `OyunCevirmen-win-Setup.exe`.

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
