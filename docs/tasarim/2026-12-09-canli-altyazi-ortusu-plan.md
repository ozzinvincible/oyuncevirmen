# Canlı altyazı örtüsü — uygulama planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Oyundaki altyazı çerçevesi belirdiği anda tamamen örtülsün, Türkçe sonra dolsun; okuma hızlansın; altyazı alanı otomatik bulunsun; hazır stil ayrı pencereyi de değiştirsin.

**Architecture:** Saf hesaplar Core'da (çerçeve bulma, gevşek yama anahtarı, alan öğrenme, stil→pencere ayarı), birim testli. Çizim `OverlayWindow`'da (iki katmanlı örtü), akış `AppController.LiveLoopAsync`'te, arayüz `MainWindow`'da.

**Tech Stack:** .NET 10, WPF, xUnit. Derleme: `"$LOCALAPPDATA/Microsoft/dotnet-sdk/dotnet.exe"`.

**Spec:** docs/tasarim/2026-12-09-canli-altyazi-ortusu.md

## Global Constraints

- Oyunun belleğine dokunulmaz; yalnız ekran görüntüsü okunur.
- Örtü zemini %100 dolu, stilin saydamlığından bağımsız; yazı rengi/tipi/çizgisi/gölgesi/konuşan rengi stilden.
- Canlı okuma varsayılanı saniyede 8 kare; işlemci hedefi < %1,5.
- Altyazı yokken ekranda boş kutu kalmaz; kutu aynı altyazıda yalnız büyür.
- Kısayol varsayılanı `Ctrl+Alt+Space` (aslını göster); bırakma algılanamazsa basınca 3 sn.
- Otomatik alan: alt %50, 1 sn'de bir; aynı bölgede 2 ayrı altyazı → kilit + profile kayıt; 60 sn boş → yeniden ara; elle çizim o oyunda kapatır.
- Gevşek yama sözlüğü yalnız düz metin anahtarlı yamalarda; GTA VI'da bellek +%40'ı geçerse yalnız < 160 harf.
- Hazır stil pencere yazı boyutları: Koyu bant 46, Sinema 52, Klasik sarı 50, Yarı saydam 46, diğerleri 48; pencere koyuluğu = stil koyuluğu (0 ise 0).
- Commit ve sürüm numarası kullanıcı onayıyla.

## Review Focus

1. Zemini düz olmayan (sahne üstü) altyazı: çerçeve bulucu tüm ekrana yayılmamalı → Task 1'de "sahne üstü yazı" testi.
2. İngilizce çevrilmeden kaybolursa örtü takılı kalmamalı → Task 6'da `CoverLifecycle` testi.
3. Okuma alanının kenarına değen panel: alanın dışına taşmamalı → Task 1'de sınır testi.
4. Gevşek anahtar yanlış satırı eşleştirmemeli (kısa satırlar) → Task 2'de "kısa satır gevşek eşleşmez" testi.
5. Otomatik alan, menü yazısını altyazı sanıp kilitlenmemeli → Task 3'te yalnız hikâye gruplarının sayılması testi.

---

### Task 1: Çerçeve bulucu (`PanelFinder`)

**Files:** Create `src/OyunCevirmen.Core/Text/PanelFinder.cs`; Test `tests/OyunCevirmen.Tests/CoreTests.cs` (yeni `PanelFinderTests`).

**Interfaces:**
- Produces: `public readonly record struct PanelResult(TextBox Panel, uint Background /*0xAARRGGBB*/ , bool Found);`
  `public static PanelResult PanelFinder.Find(byte[] bgra, int width, int height, TextBox text, TextBox limit)` —
  koordinatlar kareye oranlı (0–1). `limit` dışına çıkılmaz.

- [ ] Testler (sentetik BGRA kare üreten yardımcı `Img(w,h, bg, panelRect, panelColor, textRects)` ile):
  - `Flat_panel_is_found_to_its_edges`: 400×300, sahne gradyan, panel (40,180)-(360,280) düz #101418, yazı (60,200)-(300,250) beyaz → `Found` ve Panel ±3 px içinde, Background ≈ #101418.
  - `Panel_border_line_is_included`: aynı panel + 2 px açık gri kenar → Panel kenarı içerir (±3 px).
  - `Text_over_scene_returns_text_box_with_pad`: panel yok, yazı gradyan sahnede → `Found == false`, Panel = yazı kutusu + en çok satır yüksekliği/2 pay.
  - `Never_exceeds_limit`: limit (0,0.5)-(1,1), panel limiti aşıyor → Panel ⊆ limit.
- [ ] Testlerin derlenmediğini/kırmızı olduğunu gör.
- [ ] Uygula: zemin = yazı kutusu içindeki yazı-dışı (parlaklığı ortancaya yakın) piksellerin ortancası. Dört yöne 2 px'lik şeritlerle genişle; şeridin ortalaması zemine ΔE(RGB öklid) < 28 ve sapması < 18 iken devam. Durunca ±6 px içinde bir parlaklık sıçraması (|Δ| > 40) varsa o çizgiyi de dahil et. Üst sınırlar: yükseklik ≤ yazı yüksekliği × 3, genişlik ≤ %95, ⊆ limit. Hiçbir yöne ≥ 4 px genişlenemediyse `Found=false`.
- [ ] Testler yeşil.

### Task 2: OCR hatasına dayanıklı yama eşleşmesi

**Files:** Modify `src/OyunCevirmen.Core/Translation/PackLibrary.cs`; Test `CoreTests.cs` (`PackLooseTests`).

**Interfaces:**
- Produces: `public static string PackLibrary.LooseKey(string text)`; `Lookup` birebir bulamazsa gevşek sözlüğe bakar.

- [ ] Testler:
  - `LooseKey_folds_ocr_confusions`: `LooseKey("I'll be there, Arthur.") == LooseKey("l'll be there Arthur")`; `LooseKey("rn") == LooseKey("m")`; `LooseKey("0") == LooseKey("O")`.
  - `Lookup_finds_line_with_ocr_error`: düz metin yama `{"I'll be there in a minute, Arthur.": "Bir dakikaya oradayım, Arthur."}` → `Lookup("l'll be there in a minute Arthur")` çeviriyi döner.
  - `Short_lines_do_not_match_loosely`: yama `{"Map": "Harita"}` → `Lookup("Mop")` null (gevşek eşleşme ≥ 12 harflik anahtarla).
  - `Hashed_pack_unchanged`: anahtarları hash'li yamada gevşek arama null, birebir arama çalışır.
- [ ] Kırmızı gör.
- [ ] Uygula: `LooseKey`: küçük harf, `0→o, 1→l, i→l, |→l, rn→m, vv→w`, harf/rakam dışı her şey silinir. Yükleme sırasında düz metin anahtarlar için `_loose[HashKey(LooseKey(en))] = tr` (LooseKey ≥ 12 harf). Bellek kuralı (Global) yükleme sonrası `GC.GetTotalMemory` farkıyla ölçülüp günlüğe yazılır; aşılırsa yalnız < 160 harf.
- [ ] Yeşil.

### Task 3: Altyazı alanı öğrenici (`RegionLearner`)

**Files:** Create `src/OyunCevirmen.Core/Pipeline/RegionLearner.cs`; Test `CoreTests.cs` (`RegionLearnerTests`).

**Interfaces:**
- Produces: `public sealed class RegionLearner { public TextBox? Feed(IReadOnlyList<TextGroup> groups, DateTime now); public bool Idle(DateTime now); public void Reset(); }`
  `Feed` gruplara `StoryFilter`'ı kendisi uygular, yalnız alt %50 (Top ≥ 0.5) olanları sayar; kilitlenince bölgeyi döner (aksi null).

- [ ] Testler:
  - `Locks_after_two_different_subtitles_in_same_area`: alt ortada iki farklı cümle (farklı zamanlarda) → ikinci `Feed` kutu döner; kutu iki grubun birleşimini + 0.02 pay içerir.
  - `Same_subtitle_twice_does_not_lock`.
  - `Menu_text_is_ignored`: "Inventory|Map|Quests" grupları → null.
  - `Upper_half_ignored`.
  - `Idle_after_60_seconds_without_subtitle`.
- [ ] Kırmızı → uygula (iki altyazı "aynı bölge" sayılır: merkezleri arası < 0.15 ve dikey örtüşme) → yeşil.

### Task 4: Ayarlar ve hazır stilin pencereye etkisi

**Files:** Modify `src/OyunCevirmen.Core/Settings/AppSettings.cs`, `src/OyunCevirmen.Core/Settings/SubtitleStyle.cs`, `src/OyunCevirmen.App/UI/MainWindow.xaml.cs` (`ApplySubtitlePreset`); Test `CoreTests.cs`.

**Interfaces:**
- Produces (AppSettings): `int LiveFps = 8`, `bool LiveFpsUpgraded`, `bool AutoDetectSubtitle = true`, `string HotkeyShowOriginal = "Ctrl+Alt+Space"`, `bool Normalize()` içinde `if (!LiveFpsUpgraded) { if (LiveFps == 4) LiveFps = 8; LiveFpsUpgraded = true; }` (ayar yükleme sonrası çağrılan mevcut düzeltme noktasına).
  GameProfile: `bool RegionAuto` (alan otomatik bulunduysa true; elle çizimde false ve `AutoDetectSubtitle` o profil için kapalı sayılır: `bool AutoOff`).
  SubtitleStyle: `double WindowFontSize { get; set; } = 48;` presetlerde Global'deki değerler; `public static void ApplyWindowLook(SubtitleStyle preset, SubtitleWindowSettings w)` → `w.FontSize = preset.WindowFontSize; w.BackgroundOpacity = preset.BackgroundOpacity;`.
- [ ] Testler: `Preset_sets_window_font_and_opacity` (Sinema → 52 ve 0; Koyu bant → 46 ve 88), `Old_default_fps_upgrades_once` (4→8, 6 kalır 6, ikinci çağrıda değişmez).
- [ ] Kırmızı → uygula; `ApplySubtitlePreset` ApplyLook'tan sonra `ApplyWindowLook` çağırır, pencere stilini yeniler (`SubtitleWin?.ApplyStyle()`), pencere denetimlerini yeniden bağlar → yeşil.

### Task 5: İki katmanlı örtü (`OverlayWindow`)

**Files:** Modify `src/OyunCevirmen.App/Overlay/OverlayWindow.cs`, `src/OyunCevirmen.App/Overlay/SubtitleVisual.cs`; doğrulama `Services/UiShots.cs` (`--covertest`).

**Interfaces:**
- Consumes: Task 1 `PanelResult`.
- Produces: `public void ShowCover(TextBox panel, Color background, double cornerPx)` — dolu zemin + "…" nabız işareti (3 nokta, 900 ms opaklık döngüsü), anında (solma yok).
  `public void FillCover(string text, string? source, double lineHeight, PackTag? pack)` — örtü varsa yazıyı onun içine koyar (zemin yerinde kalır), yoksa `ShowSubtitle` gibi davranır.
  `public void ClearCover()`; `public void SetCoversHidden(bool hidden)` (aslını göster).
  Kural: aynı altyazı sürerken `ShowCover` çağrıları kutuyu yalnız büyütür (birleşim); `ClearCover` sonrası sıfırlanır.
- [ ] Uygula: zemin `Border` (opak, `background`, köşe `cornerPx`), içinde yazı katmanı: konuşan adı varsa ayrı satır (`Speaker.Split`; renk stilin `SpeakerColor`), söz altında; yazı boyutu satır yüksekliğinden, kutuya sığmazsa %10 adımla küçült (≥ 12 px), yine sığmazsa kutu aşağı büyür. Stilin zemin ayarı yazı katmanında yok sayılır.
- [ ] `--covertest` güncelle: `PanelFinder` ile paneli bul, `ShowCover` + `FillCover`; çıktıda MIRA çerçevesinin tamamı örtülü olmalı (piksel kontrolü: panel içindeki eski beyaz harf piksellerinin ortalama parlaklığı zemin ±10).
- [ ] Çalıştır: `OyunCevirmen.exe --covertest yayin/forum/01-oyun-en.jpg <scratch>/cover.png` → görüntüde çerçeve tamamen örtülü, Türkçe ad üstte sarı.

### Task 6: Canlı akış — anında örtü, hız, gecikme ölçümü, otomatik alan

**Files:** Modify `src/OyunCevirmen.App/Services/AppController.cs` (LiveLoopAsync), `src/OyunCevirmen.Core/Pipeline/LiveTiming.cs`, Create `src/OyunCevirmen.Core/Pipeline/CoverLifecycle.cs`; Test `CoreTests.cs`.

**Interfaces:**
- Consumes: Task 1, 3, 5.
- Produces: `CoverLifecycle` (saf durum makinesi): `Seen(string text, DateTime t) → CoverStep { None, Show, Grow }`, `Translated(DateTime t)`, `Gone(DateTime t) → bool clearNow` (Türkçe hiç gelmediyse true; geldiyse bugünkü en az gösterme kuralı AppController'da sürer). `LiveTiming.AddLatency(TimeSpan exposed, TimeSpan toTurkish)`; `LiveTiming.Recent → (double exposedMs, double turkishMs, int count)` son 20.
- [ ] Testler: `Cover_shows_on_first_sight`, `Same_text_grows_not_reshows`, `Gone_before_translation_clears_now`, `Gone_after_translation_waits`, `Latency_average_of_last_20`.
- [ ] Kırmızı → uygula → yeşil.
- [ ] LiveLoopAsync: her okumada metin varsa `PanelFinder.Find(frame, lastBox, region)` (kare kırpılmamış oyun karesi gerekir: bölge karesinde çalışıp sonucu `Within(region)` ile dönüştür) → `CoverLifecycle.Seen` Show/Grow ise UI'da `ShowCover`; çeviri `Show(u)` → `FillCover`; `Translated` ve `AddLatency` (ilk görülme → örtü, ilk görülme → Türkçe). Metin kaybolup `Gone` true → `ClearCover`. Günlüğe dakikalık özete gecikme eklenir.
- [ ] Otomatik alan: `AutoDetectSubtitle && !ActiveProfile.AutoOff && ActiveProfile.Region is null` iken döngü başında 1 sn'de bir oyunun tam karesinin alt yarısı okunup `RegionLearner.Feed`; kilitlenince `ActiveProfile.Region = box; RegionAuto = true; SaveSettings(); Status("Altyazı alanı bulundu.")`. `RegionAuto` iken `Idle` → `Region = null` ve aramaya dön. Elle alan çizimi (`SelectRegionAsync` başarı) → `AutoOff = true; RegionAuto = false`.
- [ ] Derle; `dotnet test` yeşil.

### Task 7: Basılı tutunca aslını göster

**Files:** Modify `src/OyunCevirmen.App/Services/HotkeyManager.cs`, `AppController.cs` (RegisterHotkeys), `MainWindow.xaml` (Kısayollar sayfasına satır).

**Interfaces:**
- Produces: `HotkeyManager.TryParse(string gesture, out uint mods, out uint vk)` (mevcut ayrıştırma dışa açılır).
- [ ] `Reg(s.HotkeyShowOriginal, ShowOriginalHeld)`: `SetCoversHidden(true)` + 40 ms `DispatcherTimer` `GetAsyncKeyState(vk) < 0` sürdükçe bekler, bırakılınca `SetCoversHidden(false)`; vk okunamazsa 3 sn sonra geri getir.
- [ ] Kısayollar sayfasına "İngilizce aslını göster (basılı tut)" satırı, diğer kısayol satırlarıyla aynı düzende.
- [ ] Derle.

### Task 8: Arayüz — Görünüm sayfası alan kartı, ana sayfada gecikme

**Files:** Modify `src/OyunCevirmen.App/UI/MainWindow.xaml` (gorunum sekmesinin en üstü), `MainWindow.xaml.cs`, `MainWindow.Home.cs`.

- [ ] "Altyazı alanı" kartı (sayfanın ilk kartı): anahtar "Altyazıyı otomatik bul" (`AutoDetectSubtitle`), düğme "Alanı kendim çiz" (`BtnRegion_Click`), "Otomatik bulmaya dön" (profilin `AutoOff=false; Region=null`), durum yazısı: "Bulundu: ekranın alt ortası" / "Aranıyor… (canlı altyazı açıkken)" / "Elle çizilen alan kullanılıyor".
- [ ] Ana sayfa istatistik alanına satır: "İngilizce görünme: ~{exposedMs} ms · Türkçe: ~{turkishMs} ms" (`count == 0` ise gizli).
- [ ] `--uishot` ile gorunum ve ana sayfa görüntüsü; kart en üstte, yazılar kesilmeden.

### Task 9: Son doğrulama

- [ ] `dotnet test tests/OyunCevirmen.Tests` → hepsi geçer.
- [ ] `dotnet build src/OyunCevirmen.App -c Debug` → hata yok, yeni uyarı yok.
- [ ] `--covertest` ve `--uishot` görüntüleri kullanıcıya gönderilir.
