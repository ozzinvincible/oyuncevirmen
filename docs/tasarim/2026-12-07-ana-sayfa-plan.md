# Ana sayfa yenilemesi — uygulama planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ana Sayfa'yı taslak resimlerdeki düzene getirmek: canlı önizleme, PS5/PC/tam ekran başlatma, Türkçe dublaj, durum kartları, güncelleme kartı, canlı sayaçlar, "Nasıl çalışır?" penceresi.

**Architecture:** Ana Sayfa `MainWindow.xaml` içinde yerinde yeniden yazılır; ana sayfa kodu yeni `UI/MainWindow.Home.cs` kısmi sınıfına taşınır. Sayaçlar Core'da test edilebilir `LiveStats` sınıfı; dublaj ve PS5 sesi `RemotePlaySettings` alanları ve `RemotePlayService` davranışıdır. Rehber kod ile kurulan `UI/HowItWorksWindow.cs`; adım metinleri Core'daki `HowItWorksContent`'tedir (test edilebilsin).

**Tech Stack:** .NET 10, WPF, xUnit, Velopack 1.2.161 (`VelopackAsset.NotesMarkdown`).

**Spec:** `docs/tasarim/2026-12-07-ana-sayfa.md`; resimler `docs/tasarim/ana-sayfa-taslak.png`, `nasil-calisir-taslak.png`, `nasil-dublaj-taslak.png`.

## Global Constraints
- Bütün metinler Türkçe. Sürüm 1.0.0 kalır. Kayıt/yükleme kullanıcı izni olmadan yapılmaz.
- Sol menü, logo ve sol alttaki durum + Instagram kartı değişmez.
- Başka uygulamanın adı, resmi, renkleri kullanılmaz; renkler mevcut kimlik: vurgu `#2FD3A8`/`#5FE6C2`, PS5 düğmesi geçişi `#0E8C73 → #136B8E → #1C3E91`, dublaj mor `#8B5CF6`, güncelleme sarı `#F5B83D`.
- Dublaj adresi tam olarak `https://capiche.gg/tr`.
- Gizli PS5 penceresi yalnız dublaj kapalıyken ekran dışına alınır; dublaj açıkken normal, küçültülmemiş pencere.
- Derleme: `scratchpad\b.ps1` "DERLENDI"; testler `dotnet test tests/OyunCevirmen.Tests` hepsi geçer.

## Review Focus
1. PS5 eşleştirilmemişken "PS5'te başlat": hata değil, PS5 bölümüne gidip ne yapılacağını söyler.
2. Bir kip çalışırken başka başlat düğmesine basmak: önceki kip durur, yenisi başlar; iki canlı döngü aynı anda çalışmaz.
3. Güncelleme yokken / geliştirici sürümünde güncelleme kartı hiç görünmez; sürüm notu boşsa "Neler değişti?" gizli.
4. Hiç çeviri yokken sayaçlar "0", "—" gösterir; sıfıra bölme olmaz.
5. Ana sayfa açıkken önizleme kaynak ekranı kendi penceresini göstermez (mevcut `ShouldHideSelfFromPreview` ana sekmede de geçerli) ve sekme değişince önizleme durur.

---

### Task 1: Canlı sayaçlar (LiveStats)

**Files:** Create `src/OyunCevirmen.Core/Pipeline/LiveStats.cs`; Modify `src/OyunCevirmen.App/Services/AppController.cs` (canlı döngü ve canlı tam ekran döngüsünde son çeviri sonucu); Test `tests/OyunCevirmen.Tests/LiveStatsTests.cs`.

**Interfaces — Produces:**
- `public sealed class LiveStats { void Record(TranslationOrigin origin, TimeSpan elapsed, DateTime at); LiveStatsSnapshot Snapshot(DateTime now); void Reset(); }`
- `public readonly record struct LiveStatsSnapshot(int LinesPerMinute, int ReadyPercent, double? AverageSeconds, IReadOnlyList<int> Buckets);` — `Buckets`: son 60 sn, 12 adet 5 sn'lik dilimde satır sayısı (eskiden yeniye).
- `AppController.Stats` (`LiveStats`, get-only), `AppController.StatsChanged` (`event Action?`).

- [ ] Testler: `Empty_snapshot_is_zero` (0, 0, null); `Counts_only_last_minute` (70 sn önceki kayıt sayılmaz); `Ready_percent_counts_pack_and_cache` (Pack+Cache+Unchanged = hazır; 2 hazır 2 Fast/Quality → 50); `Average_seconds_over_last_minute` (0,2 ve 0,6 sn → 0,4); `Buckets_has_twelve_slots` (3 sn önceki kayıt son dilimde, 58 sn önceki ilk dilimde).
- [ ] Testlerin başarısız olduğunu gör.
- [ ] `LiveStats`'ı yaz (kilitli kuyruk, 60 sn penceresi, `Unchanged` hazır sayılır).
- [ ] AppController: `TranslateAsync` başlamadan `Stopwatch`; sonuç gelince `Stats.Record(results[0].Origin, sw.Elapsed, DateTime.UtcNow)` ve `StatsChanged`. `StartLive`/`StartLiveScreen` çağrılarında `Stats.Reset()`.
- [ ] Testler geçer; derleme DERLENDI.

### Task 2: Türkçe dublaj ve PS5 sesi (RemotePlay)

**Files:** Modify `src/OyunCevirmen.Core/Settings/AppSettings.cs` (`RemotePlaySettings`), `src/OyunCevirmen.App/Services/RemotePlayService.cs`; Test `tests/OyunCevirmen.Tests/RemotePlayTests.cs`.

**Interfaces — Produces:**
- `RemotePlaySettings.Dubbing` (bool, varsayılan false), `RemotePlaySettings.PcAudio` (bool, varsayılan false).
- `RemotePlaySettings.HideStreamWindow => Embedded && !Dubbing` (Core'da, test edilebilir).
- `RemotePlaySettings.AudioVolume => PcAudio ? "100" : "0"`.
- `public const string DubbingUrl = "https://capiche.gg/tr";` ve `public static void OpenDubbingSite()` (`RemotePlayService`, `UseShellExecute = true`).
- `RemotePlayService.ShowNormal(IntPtr hwnd)`: birincil ekranın çalışma alanında 1280×720 istemci, `SW_SHOWNOACTIVATE`, görev çubuğunda görünür; küçültülmez.

- [ ] Testler: `Dubbing_keeps_stream_window_visible` (`Embedded=true, Dubbing=true` → `HideStreamWindow == false`; `Dubbing=false` → true); `Pc_audio_sets_volume` ("100"/"0"); eski ayar dosyası (alanlar yok) yüklenince ikisi false.
- [ ] Başarısız olduğunu gör; alanları ekle; geçer.
- [ ] `PrepareProfile` `audio_volume`'u `Default` ile değil her seferinde `rp.AudioVolume` ile yazar (imza: `PrepareProfile(string registKey, byte[] morning, string mac, string audioVolume)`; `UiShots`/test çağıranları güncelle).
- [ ] `LaunchAsync`: `embedded` yerine `rp.HideStreamWindow`; dublaj açıksa `ShowNormal(hwnd)`, görüntü gelince `OpenDubbingSite()` ve durum "Görüntü aktarılıyor… Türkçe dublaj için tarayıcıda capiche.gg açıldı."
- [ ] Derle.

### Task 3: "Nasıl çalışır?" penceresi

**Files:** Create `src/OyunCevirmen.Core/Help/HowItWorksContent.cs`, `src/OyunCevirmen.App/UI/HowItWorksWindow.cs`; Test `tests/OyunCevirmen.Tests/HowItWorksTests.cs`.

**Interfaces — Produces:**
- `public enum HelpPath { Ps5, Pc, FullScreen, Dubbing }`
- `public sealed record HelpStep(string Title, string Text);` `public sealed record HelpGuide(HelpPath Path, string Tab, string Heading, string Intro, IReadOnlyList<HelpStep> Steps, string ActionText);`
- `public static class HowItWorksContent { static IReadOnlyList<HelpGuide> All; static HelpGuide For(HelpPath p); }`
- `public sealed class HowItWorksWindow : Window { HowItWorksWindow(HelpPath start); event Action<HelpPath>? ActionRequested; }` — sahip pencerenin üstünde, karartmalı, 940 genişlik; üstte 4 sekme, solda numaralı adımlar (yapılan ✓, seçili vurgulu), sağda adımın çizimi (PS5: 8 haneli kod kutuları; Dublaj: pencere seçici listesi, "chiaki" satırı seçili), altta nokta göstergesi, Geri/İleri, eylem düğmesi.

- [ ] Testler: `Has_four_guides` (Ps5, Pc, FullScreen, Dubbing); her rehber 3–5 adım; `Dubbing_guide_mentions_chiaki_and_site` (adımlardan biri "chiaki", Intro ya da adımlar "capiche.gg" içerir); Ps5 rehberi "Aygıtı Eşle" içerir.
- [ ] Başarısız gör; içerik metinlerini taslak resimlerdeki metinlerle yaz (`nasil-calisir-taslak.png`, `nasil-dublaj-taslak.png`); Pc: alanı seç → "PC'de başlat" (F10) → altyazı ayrı pencere/ekranda; FullScreen: "PC tam ekran" (Ctrl+F10) → menüler/yazılar yerinde Türkçe → kapatmak için yeniden bas.
- [ ] Pencereyi yaz (yalnız kodla, `PsnLoginWindow` gibi). Eylem: Ps5 → `ActionRequested(Ps5)` (ana pencere PS5 bölümünü açar), Pc/FullScreen → ilgili başlatma, Dubbing → `OpenDubbingSite()`.
- [ ] Testler geçer; derle.

### Task 4: Yeni Ana Sayfa

**Files:** Modify `src/OyunCevirmen.App/UI/MainWindow.xaml` (Ana Sayfa `TabItem` içeriği, satır ~406–606), Create `src/OyunCevirmen.App/UI/MainWindow.Home.cs`, Modify `src/OyunCevirmen.App/UI/MainWindow.xaml.cs` (önizleme ve `RefreshState`/`RefreshSummary`), `src/OyunCevirmen.App/UI/RegionEditor.cs`, `src/OyunCevirmen.App/Services/Support.cs` (`Updater`).

**Interfaces — Consumes:** Task 1 `Stats`/`StatsChanged`; Task 2 `Dubbing`, `PcAudio`, `OpenDubbingSite`; Task 3 `HowItWorksWindow`.
**Produces:** `Updater.PendingNotes` (`string?`, `_pending?.TargetFullRelease.NotesMarkdown`); `RegionEditor.ReadOnly` (bool; true iken fare olayları yok sayılır, tutamaçlar gizli, etiket "Okunan alan").

- [ ] XAML: taslak `ana-sayfa-taslak.png` düzeni — başlık + durum hapı + "Nasıl çalışır?"; solda `HomePreview` (`ui:RegionEditor ReadOnly="True"`, 16:9) üstünde etiketler ("CANLI · kaynak adı", çözünürlük), "Alanı değiştir" (→ `SelectTab("kaynak")`); altında dublaj şeridi (`HomeDubbing` anahtar, `HomePcAudio` hoparlör) PS5 sütununun üstünde; üç başlat düğmesi `StartPs5`, `StartPc`, `StartFull`; bağlantı satırı (okuma alanı Ctrl+F9, tek sefer F9, Gemini görsel, örnek göster); sağda 2×2 kartlar (`CardPs5`, `CardScreen`, `CardGame` içinde `HomeProfile`, `CardEngine`), `UpdateCard`, canlı akış (`StatLines`, `StatReady`, `StatAvg`, çubuk grafik `Buckets`), son çeviri (`LastTr`, `LastEn`, Kopyala), "Olaylar" açılır (`LogList`).
- [ ] Kod arkasındaki eski adlara (`BtnScreen`, `ScreenTitle`, `KeyScreen`, `LiveTitle`, `LiveGlyph`, `BtnLiveScreen`, `LiveScreenTitle`, `LiveScreenGlyph`, `KeyLive`, `KeyLiveScreen`, `KeyVision`, `KeyRegion`, `HeroState`, `HeroDot`, `EngineSummary`, `OnlinePanel`, `OnlineDot`, `OnlineText`, `AccountCard`…) yapılan her başvuru ya yeni öğeye taşınır ya kaldırılır; derleme hatası kalmaz.
- [ ] Önizleme: `PreviewWanted` "ana" sekmesinde de doğru; `PreviewTickAsync` kareyi seçili sekmedeki düzenleyiciye verir; `HomePreview.Region` ayardaki bölgeyi gösterir. Görüntü yoksa boş durum: "Siz oynarken Türkçe altyazı burada görünür".
- [ ] `MainWindow.Home.cs`: `StartPs5_Click` (eşleşme yoksa `SelectTab("ps5")` + durum mesajı; varsa diğer kipleri durdur, `ToggleStreamAsync`), `StartPc_Click` (PS5 akışını ve tam ekranı durdur, `Source = Screen`, `StartLive`), `StartFull_Click` (`ToggleLiveScreen`, diğerlerini durdur); çalışan düğme "Durdur" rozeti; `RefreshHome()` kartları, güncelleme kartını (`UpdateReady`), sayaçları doldurur; `StateChanged`, `RemotePlay.Changed`, `StatsChanged`, `TranslationChanged` ile çağrılır. Kart tıklamaları: PS5 → "ps5", Ekran → "kaynak", Çeviri → "ceviri".
- [ ] Bağlantı satırına "Altyazı yerini ayarla" düğmesi (`HomePlaceSubtitle`): altyazı penceresini açar (kapalıysa `Enabled = true`) ve yerleştirme kipine sokar (`SetEditing(true)`; Görünüm sekmesindeki mevcut düğmeyle aynı işlev); kullanıcı sürükleyip bırakır, çift tıklayınca kaydedilir. Sol menüde "Görünüm" adı "Görünüm & Altyazı" olur.
- [ ] Güncelleme kartı: `Şimdi güncelle` → `ApplyAndRestart`; "Neler değişti?" notu açıp kapar, not boşsa gizli.
- [ ] Derle; `--uishot` ile `sekme-ana.png` al, taslakla karşılaştır; Review Focus 1–5'i elle dene.

### Task 5: Paket ve kurulum
- [ ] Tüm testler geçer; `.\installer\Paketle.ps1 -Version 1.0.0 -SkipTests`; `explorer.exe` ile kur; uygulamanın yeniden açıldığını doğrula.
