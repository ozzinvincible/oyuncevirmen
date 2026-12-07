# Oyun Çevirmen — Plan

PC oyunlarında ve PS5'te (Remote Play / yakalama kartı) ekrandaki İngilizce yazıları okuyup Türkçeye çeviren,
çeviriyi oyunun üstüne, ikinci ekrana (telefon, tablet, TV tarayıcısı) ya da OBS'e yazan Windows uygulaması.

GameTranslator (Sefflex, AGPL-3.0) incelendi; kodu kopyalanmadı, fikirler örnek alındı ve her şey sıfırdan yazıldı.
Yalnızca GameTranslator'ın hazır yama dosyalarını (format 2, `.json.gz`) okuyabilmek için dosya biçimine uyuldu.

## Mimari

```
OyunCevirmen/
  src/OyunCevirmen.Core    net10.0   — platformdan bağımsız mantık (test edilir)
      Text/          sadeleştirme, benzerlik, OCR çöpü temizleme, ekran gruplama, konuşmacı adı
      Pipeline/      değişiklik takibi (ReadScheduler), altyazı sabitleme (SubtitleStabilizer)
      Translation/   motorlar (Gemini, Ollama, OpenAI uyumlu, MyMemory, Google ücretsiz), önbellek, sözlük,
                     hazır yamalar (PackLibrary), melez çeviri servisi
      Settings/      ayarlar, oyun profilleri
      Server/        ikinci ekran / OBS için küçük HTTP sunucusu (8787)
  src/OyunCevirmen.App     net10.0-windows (WPF) — arayüz, ekran yakalama, OCR, katman, kısayollar, tepsi
  tests/OyunCevirmen.Tests xUnit
  installer/               Paketle.ps1 (yayımlama + Velopack: Setup.exe, taşınabilir zip, güncelleme paketi)
  docs/                    rehber.html (dağıtılacak resimli kullanıcı rehberi), YAYINCI.md (yayın + hesap kurulumu)
```

## Akış

1. **Yakalama:** Ekran (PC oyunu, monitör) ya da pencere (PS Remote Play, chiaki-ng, yakalama kartı / OBS
   projektörü). GDI BitBlt / PrintWindow(PW_RENDERFULLCONTENT). Katman penceresi
   `WDA_EXCLUDEFROMCAPTURE` ile yakalamadan hariç tutulur, kendi yazısını okumaz.
2. **OCR:** Windows OCR (varsayılan; en-US yoksa yüklü Latin dili) ya da PaddleOCR (ONNX Runtime + DirectML,
   NVIDIA/AMD/Intel ekran kartında).
3. **Temizlik:** kumanda/OCR çöpü atılır, satırlar gruplara ve paragraflara ayrılır, konuşmacı adı ayrılır.
4. **Çeviri zinciri:** hazır yama → önbellek → (sözlük kuralları ve oyun bağlamıyla) motor.
   - Gemini API (kaliteli, bağlamlı, ücretsiz katman var)
   - Ollama (yerel, NVIDIA ekran kartında, internetsiz, ücretsiz)
   - OpenAI uyumlu sunucu (LM Studio, llama.cpp…)
   - MyMemory (ücretsiz, anahtarsız, resmî API; günlük sınırlı) — varsayılan yedek motor
   - Google Çeviri (resmî olmayan uç; .NET istemcilerini bot sayıp 429 ile engelliyor, yalnızca seçenek olarak kaldı)
   - **Melez mod:** hızlı motor hemen gösterir, Gemini gelince yerine geçer. Hata/kota olursa yedek motora düşer.
5. **Gösterim:** oyunun üstünde saydam, tıklama geçiren katman (her çeviri kendi İngilizce yazısının üstünde)
   ya da altyazı bandı; ikinci ekran sayfası `/ekran`, OBS sayfası `/obs`.

## Modlar

- **F9 — Ekranı çevir:** tüm ekran bir kez okunur, gruplar yerlerine çevrilir. Tekrar F9 kapatır.
- **F10 — Canlı bölge takibi:** seçilen altyazı/diyalog bölgesi sürekli izlenir; değişince ve kararlı hale gelince çevrilir.
- **Ctrl+F10 — Canlı tam ekran:** ekran ~1 sn'de bir okunur, yalnız yeni yazılar çevrilir.
- **Ctrl+F9 — Bölge seç**, **Ctrl+Shift+F9 — Katmanı gizle/göster**. Hepsi ayarlardan değiştirilebilir.
- **Gemini görsel mod:** ekran görüntüsü doğrudan Gemini'ye gider, okuma + çeviri tek adımda (menülerde güçlü).

## PS5

- PS Remote Play (resmi) ya da chiaki-ng penceresi kaynak seçilir ("PS5 penceresini bul" düğmesi).
- Kumanda TV'den kopmasın diye PC'de ikinci PSN hesabı kullanılır (rehberde adım adım).
- Oyuncu TV'ye bakıyorsa çeviri: telefonda/tablette `http://<pc-ip>:8787/ekran` (QR kod), TV'nin web
  tarayıcısında aynı adres ya da OBS. PC monitöründe oynuyorsa katman Remote Play penceresinin üstüne çizilir.
- Yakalama kartı: kartın yazılımının / OBS projektörünün penceresi kaynak seçilir.

### PS5 görüntüsünün ÜSTÜNE çeviri basmak (TV'de)

1. **Görüntüyü PC'den geçir:** PS5 → yakalama kartı → PC → (PC'nin HDMI çıkışı) TV. Kartın önizlemesi / OBS
   projektörü tam ekran açılır, Oyun Çevirmen katmanı o pencerenin üstüne, yazıların tam yerine basar.
   ~30-60 ms gecikme; PS5'te HDCP kapatılmalı. Remote Play tam ekran da aynı yolla çalışır.
2. **Donanım keyer (ör. Blackmagic ATEM Mini):** PS5 bir girişe, PC'nin "Keyer çıkışı" (seçilen monitörde düz
   yeşil zemin üstünde yalnız çeviriler) diğer girişe; ATEM chroma/luma key ile üst üste koyar. Neredeyse sıfır
   gecikme, ama çıkış en çok 1080p60.
3. **TV uygulaması (5. aşama) — yakalama kartı GEREKMEYEN yol:** PS5 HDMI ile TV'ye bağlı kalır (0 gecikme).
   PC aynı anda Remote Play ile (ikinci PSN hesabı) görüntüyü okur ve çevirir. Android TV / Google TV'deki küçük
   uygulama ("diğer uygulamaların üzerinde göster" izniyle) çevirileri HDMI görüntüsünün üstüne, yazıların yerine
   basar. PS5'in kendisine yazılım yüklenemediği için ek donanımsız tek yol budur. PC tarafı hazır:
   `/api/durum` her çeviriyi kareye oranla konumuyla (box) verir. LG/Samsung'da üstüne çizme kısıtlı;
   orada yedek yol telefon/tablet ikinci ekran.

## Dağıtım ve güncelleme

- GitHub deposu + GitHub Releases. Velopack ile otomatik güncelleme (açılışta denetler, arka planda indirir,
  yeniden başlatınca kurar). `.github/workflows/release.yml` etiket (v1.2.3) itilince paketler ve yayınlar.
- Depo kullanıcı tarafından açılır; adres `src/OyunCevirmen.App/UpdateConfig.cs` içinde tek satır.

## Kurulum rehberi

- Uygulamada **Kurulum Rehberi** sekmesi: adım adım anlatım + canlı **Sistem kontrolü** (İngilizce OCR paketi,
  ekran kartı, Ollama, model, Gemini anahtarı, ikinci ekran sunucusu, güvenlik duvarı) ve tek tık düzeltme
  düğmeleri (OCR paketini kur, Ollama'yı kur, modeli indir, güvenlik duvarı izni).
- `docs/rehber.html`: dağıtılacak tek sayfalık resimli rehber (PC ve PS5 ayrı yollar, SSS, sorun giderme).
- Kurulum: Velopack `OyunCevirmen-win-Setup.exe` (yönetici izni istemez; kısayollar, Program Ekle/Kaldır kaydı,
  otomatik güncelleme). Güvenlik duvarı kuralı ve İngilizce OCR paketi uygulamanın Sistem kontrolünden kurulur.

## Hesap ve deneme

- Supabase Auth: e-posta/şifre kayıt-giriş, Google ile giriş (PKCE, tarayıcı 127.0.0.1:53682'ye döner), oturum
  yenileme; oturum DPAPI ile şifreli. Ayarlar `AuthConfig.cs` ya da GitHub depo değişkenleri (SUPABASE_URL,
  SUPABASE_ANON_KEY). Boşsa hesap sistemi kapalı.
- Kayıtsız 30 dakika deneme; yalnızca çeviri çalışırken sayılır, şifreli olarak dosya + kayıt defterinde tutulur.

## Aşamalar

1. **Temel:** yakalama, Windows OCR, Gemini + MyMemory + Ollama motorları, F9 tam ekran çeviri, katman,
   tepsi simgesi, ayarlar penceresi.
2. **Canlı bölge:** bölge seçici, değişiklik takibi, altyazı sabitleme, kalıcı önbellek, altyazı bandı.
3. **Melez ve profiller:** melez mod, yedek motor, oyun profilleri (bağlam + sözlük), Gemini görsel mod,
   Ollama kur/model indir düğmeleri, canlı tam ekran.
4. **PS5 ve dağıtım:** pencere kaynağı + PS5 bul, ikinci ekran / OBS sunucusu + QR, PaddleOCR (GPU),
   GameTranslator yama okuma, kurulum rehberi sekmesi + sistem kontrolü, paketleme ve kurulum betikleri,
   `docs/rehber.html`, Velopack güncelleme, keyer çıkışı.
5. **Android TV katman uygulaması** (sonraki adım): Kotlin, `SYSTEM_ALERT_WINDOW`, ağdaki PC'yi bulur,
   `/api/durum`'u dinler, çevirileri HDMI görüntüsünün üstüne konumuyla çizer. Android SDK kurulumu ve gerçek
   TV'de deneme gerektirir.
