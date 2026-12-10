using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OyunCevirmen.App.Capture;
using OyunCevirmen.App.Native;
using OyunCevirmen.App.Ocr;
using OyunCevirmen.App.Overlay;
using OyunCevirmen.Core.Pipeline;
using OyunCevirmen.Core.Server;
using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Text;
using OyunCevirmen.Core.Translation;
using TextBox = OyunCevirmen.Core.Text.TextBox;

namespace OyunCevirmen.App.Services;

/// <summary>Uygulamanın beyni: ayarlar, motorlar, katmanlar, modlar ve kısayollar.</summary>
public sealed partial class AppController : IDisposable
{
    private readonly Dispatcher _ui;
    private readonly SemaphoreSlim _ocrGate = new(1, 1);
    private TranslatorOptions _options = new();
    private IOcrEngine? _ocr;
    private string _ocrKey = "";
    private (string Title, IntPtr Handle) _windowCache;

    private CancellationTokenSource? _screenCts;
    private CancellationTokenSource? _liveCts;
    private CancellationTokenSource? _liveScreenCts;
    private DispatcherTimer? _screenHideTimer;

    public AppSettings Settings { get; private set; }
    public TranslationCache Cache { get; }
    public PackLibrary Packs { get; } = new();
    public TranslationService Translation { get; }
    public GeminiTranslator Gemini { get; }
    public Translation.MarianTranslator Local { get; } = new();

    /// <summary>Ekran görüntüsü/deneme modu: arka plan işleri başlatılmaz.</summary>
    public bool QuietStart { get; set; }
        public SubtitleHub Hub { get; } = new();
    public SubtitleServer Server { get; }
    public Updater Updater { get; } = new();
    /// <summary>Ana ekrandaki çevrimiçi kişi sayacı (sunucu adresi yoksa çalışmaz).</summary>
    public OnlineCounter Counter { get; private set; } = null!;
    /// <summary>Uygulama içi PS5 Uzaktan Oynatma (Sony girişi, eşleştirme, gizli yayın penceresi).</summary>
    public RemotePlayService RemotePlay { get; private set; } = null!;
    /// <summary>PSN çevrimiçi durumundan PS5'te açık oyunu okur.</summary>
    public PsnPresenceService Presence { get; private set; } = null!;
    public OverlayWindow Overlay { get; private set; } = null!;
    public OverlayWindow? Keyer { get; private set; }
    public HotkeyManager? Hotkeys { get; private set; }
    public PaddleOcr Paddle { get; } = new();

    public bool ScreenShown { get; private set; }
    public bool LiveRunning => _liveCts is not null;
    public bool LiveScreenRunning => _liveScreenCts is not null;
    public bool OverlayHidden { get; private set; }
    public string LastSource { get; private set; } = "";
    public string LastTranslation { get; private set; } = "";
    /// <summary>Çeviri başlatmadan önce sorulur (hesap / deneme süresi). false dönerse işlem başlamaz.</summary>
    public Func<bool>? AccessCheck { get; set; }
    /// <summary>Hesap ve deneme süresi yöneticisi (App kurar).</summary>
    public AccessManager? Access { get; set; }
    /// <summary>Öndeki oyunu tanıyıp profilini açar (App kurar; test kiplerinde yok).</summary>
    public GameDetector? Games { get; set; }
    /// <summary>Şu an bir çeviri modu çalışıyor ya da ekranda çeviri var mı (deneme süresi sayımı için).</summary>
    public bool IsActive => ScreenShown || LiveRunning || LiveScreenRunning || _screenCts is not null;
    private bool Allowed()
    {
        // Zorunlu güncelleme bekliyorsa çeviri başlatılamaz (kısayollar dahil); güncelleme penceresi yeniden öne gelir.
        if (UpdateRequired) { ForcedUpdate?.Invoke(); return false; }
        return AccessCheck?.Invoke() ?? true;
    }
    /// <summary>Kullanılan sürüm 3 ya da daha çok sürüm geride: güncellenmeden çeviri yapılamaz.</summary>
    public bool UpdateRequired { get; private set; }
    /// <summary>Zorunlu güncelleme penceresi gösterilsin (UI iş parçacığında tetiklenir).</summary>
    public event Action? ForcedUpdate;
    public IReadOnlyList<string> HotkeyErrors { get; private set; } = Array.Empty<string>();

    /// <summary>Mod değişti (düğmeler güncellensin).</summary>
    public event Action? StateChanged;
    /// <summary>Kullanıcıya gösterilecek durum satırı.</summary>
    public event Action<string>? StatusChanged;
    /// <summary>Son çeviri değişti.</summary>
    public event Action? TranslationChanged;

    /// <summary>Ana sayfadaki canlı akış sayaçları (son bir dakika).</summary>
    public LiveStats Stats { get; } = new();
    public event Action? StatsChanged;

    private void RecordStats(IReadOnlyList<TranslationUpdate> results, TimeSpan elapsed)
    {
        var now = DateTime.UtcNow;
        foreach (var r in results) Stats.Record(r.Origin, elapsed, now);
        if (results.Count > 0) StatsChanged?.Invoke();
    }

    public AppController(Dispatcher ui)
    {
        _ui = ui;
        Settings = SettingsStore.Load();
        RefreshOptions();
        Cache = new TranslationCache();
        Gemini = new GeminiTranslator(() => _options) { Log = m => Log.Info(m) };
        Gemini.ModelReplaced += model => _ui.BeginInvoke(() =>
        {
            Settings.GeminiModel = model;
            SaveSettings();
            Status($"Seçili Gemini modeli artık kullanılamıyor; '{model}' modeline geçildi.", overlaySeconds: 5);
        });
        var engines = new ITranslator[] { Gemini, Local, new OpenAiCompatibleTranslator(() => _options), new GoogleFreeTranslator(), new MyMemoryTranslator(() => _options) };
        Translation = new TranslationService(() => Settings, engines, Cache, Packs);
        Translation.Status += msg => Status(msg, overlaySeconds: 5);
        Translation.SourceObserver = ObserveForGame;
        Server = new SubtitleServer(Hub, () => Settings) { IconProvider = GameIcons.PngFor };
    }

    public void Initialize()
    {
        Counter = new OnlineCounter(() => Settings, () => Updater?.CurrentVersion ?? "", () => Access?.Auth.Session?.Email);
        RemotePlay = new RemotePlayService(() => Settings, () =>
        {
            try { SettingsStore.Save(Settings); }
            catch (Exception e) { Log.Error("Ayarlar kaydedilemedi", e); }
        });
        Presence = new PsnPresenceService(() => Settings, () =>
        {
            try { SettingsStore.Save(Settings); }
            catch (Exception e) { Log.Error("Ayarlar kaydedilemedi", e); }
        });
        // Her açılışta yama seçimi boş başlar: yama yalnız oyun algılanınca ya da kullanıcı seçince bağlanır
        // (önceki oturumdan kalan yama, bu sefer başka oyun oynanıyorsa yanlış "hazır çeviri" verirdi).
        if (!QuietStart)
            foreach (var p in Settings.Profiles)
            {
                p.PackPath = null;
                p.ManualGame = null;
                p.ManualGameSince = null;
            }
        if (OnlineCounter.EnsureInstallId(Settings) && !QuietStart)
        {
            try { SettingsStore.Save(Settings); }
            catch (Exception e) { Log.Error("Ayarlar kaydedilemedi", e); }
        }
        if (!QuietStart) Counter.Start();
        Overlay = new OverlayWindow(() => Settings);
        Overlay.Show();
        Overlay.SetTarget(DefaultTarget().Bounds);
        ApplySubtitleWindow();
        // Parsec / OBS gibi ekranı yakalayan programlar açılıp kapandıkça katmanın onlarda görünürlüğünü ayarla.
        ApplyStreamOverlay();
        _streamTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _streamTimer.Tick += (_, _) => ApplyStreamOverlay();
        _streamTimer.Start();
        Hotkeys = new HotkeyManager();
        RegisterHotkeys();
        ApplyServer();
        LoadPack();
        // Yerel çeviri seçiliyse modeli şimdiden ekran kartına yükle: ilk çeviri beklemesin.
        if ((Settings.MainEngine == EngineKind.LocalGpu || Settings.FastEngine == EngineKind.LocalGpu) && OyunCevirmen.App.Translation.MarianTranslator.ModelsPresent())
            _ = Local.WarmUpAsync().ContinueWith(t => { if (t.Exception is not null) Log.Error("Yerel çeviri ön yükleme", t.Exception); });
        _ = Task.Run(UpdateLoopAsync);
        // Varsayılan okuyucu PaddleOCR: modelleri yoksa şimdiden indir (inene kadar Windows OCR okur).
        if (!QuietStart && Settings.Ocr == OcrEngineKind.Paddle) EnsurePaddleModels();
        // Altyazıdan oyun tanıma için yama dizini (açılışı yavaşlatmasın diye biraz sonra).
        if (!QuietStart) _ = Task.Delay(TimeSpan.FromSeconds(3)).ContinueWith(_ => BuildPackIndex());
        // Hazır yamalar GitHub'daki yama deposundan indirilir ve güncel tutulur.
        if (!QuietStart) _ = Task.Run(PackSyncLoopAsync);
    }

    // ===================== Hazır yama deposu =====================

    private PoolReporter? _pool;
    /// <summary>Hazır yamada olmayan satırları topluluk havuzuna gönderen servis.</summary>
    public PoolReporter Pool => _pool ??= new PoolReporter(() => Updater.CurrentVersion);

    /// <summary>
    /// Ekrana gelen çeviri hazır yamadan değilse ve oyun yama deposundaysa, satır topluluk havuzuna eklenir.
    /// </summary>
    private void ReportToPool(string source, TranslationOrigin origin)
    {
        if (!Settings.SharePoolLines || origin is TranslationOrigin.Pack or TranslationOrigin.Unchanged or TranslationOrigin.None) return;
        try
        {
            // Oyun kimliği: depodan yüklü yama (aynı oyunsa) ya da mağaza kaydından / PS5'ten kesin tanınan oyun.
            // Hiçbiri yoksa ve yama yüklü değilse, kullanıcının "Yeni oyun ekle" ile yazdığı ad kullanılır.
            var tag = CurrentPackTag();
            var detected = Games?.CurrentIdentity;
            if (detected is not null && Settings.PoolOptOut.Contains(detected.Id)) return;
            // Kullanıcı katkı penceresinde oyunun adını düzelttiyse havuzda o ad kullanılır.
            if (detected is not null && Settings.PoolNames.TryGetValue(detected.Id, out var named))
                detected = GameIdentity.Create(named, "elle", detected.StoreId) ?? detected;
            var identity = detected ?? (tag is null ? ManualIdentity(Settings.ActiveProfile) : null);
            var gid = GameIdentity.PoolGameId(tag?.Id, tag?.Title, tag is not null && Store.Remote.ContainsKey(tag.Id), identity);
            if (gid is null)
            {
                // Oyun tanınamadı ve yama yok: birkaç satır çevrildikten sonra (altyazıdan tanıma fırsatı bulsun)
                // kullanıcıya oyunun adını yazıp havuza katkı vermek isteyip istemediği bir kez sorulur.
                if (tag is null && !_unknownInviteAsked && ++_unknownLines >= 5)
                {
                    _unknownInviteAsked = true;
                    Log.Info("Oyun tanınamadı ve hazır yaması yok; adı yazıp havuza katkı soruluyor.");
                    PoolInvite?.Invoke(null);
                }
                return;
            }
            // Çok satırlı altyazıda her satır ayrı gönderilir.
            foreach (var line in source.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (Packs.Lookup(line) is null) Pool.Add(gid, line);
        }
        catch (Exception e) { Log.Error("Topluluk havuzu", e); }
    }

    /// <summary>Algılanan oyunun hazır yaması yok: kullanıcıya havuza katkı sorulsun (her oyun için bir kez).</summary>
    /// <remarks>Oyun tanınamadıysa null gelir: pencerede ad kutusu boş açılır.</remarks>
    public event Action<GameIdentity?>? PoolInvite;
    private bool _unknownInviteAsked;
    private int _unknownLines;

    /// <summary>
    /// Oyun kesin tanındı (mağaza kaydı ya da PSN) ama listede hazır yaması yoksa katkı penceresini ister.
    /// Topluluk havuzu yaması (pool-…) olan oyun listede sayılır.
    /// </summary>
    public void CheckPoolInvite(GameIdentity? game)
    {
        if (game is null || PackCatalog.Match(AvailablePacks, game.Title, null) is not null) return;
        if (Settings.PoolInviteAsked.Contains(game.Id))
        {
            // Daha önce onaylanmış oyun yeniden açıldı: sormadan seçili oyun yapılır (Hazır Yama Seç'te görünür).
            if (!Settings.PoolOptOut.Contains(game.Id))
                SelectPoolGame(Settings.PoolNames.TryGetValue(game.Id, out var named) ? named : game.Title);
            return;
        }
        Log.Info($"Hazır yaması olmayan oyun algılandı: {game.Title} ({game.Source}); havuza katkı soruluyor.");
        PoolInvite?.Invoke(game);
    }

    /// <summary>
    /// Katkı penceresinin cevabı. <paramref name="title"/> null ise kullanıcı istemedi: bu oyunun satırları gönderilmez.
    /// Ad düzeltildiyse havuzda o ad kullanılır.
    /// </summary>
    public void AnswerPoolInvite(GameIdentity? game, string? title)
    {
        var s = Settings;
        if (game is null)
        {
            // Tanınmayan oyun: yazılan ad profile yazılır (bu oturum boyunca), satırlar o adla havuza gider.
            if (title is null) { Log.Info("Tanınmayan oyun için havuza katkı istenmedi."); return; }
            s.SharePoolLines = true;
            var (added, pack) = SelectPoolGame(title);
            if (added is null) return;
            if (pack is not null) Status($"{added.Title} için hazır yama bulundu ve bağlandı: {pack.GameTitle}.", overlaySeconds: 4);
            else Status($"Teşekkürler! {added.Title} seçildi; çevrilen yeni satırlar topluluk havuzuna gidecek, her gece hazır yamaya eklenir.", overlaySeconds: 4);
            return;
        }
        if (!s.PoolInviteAsked.Contains(game.Id)) s.PoolInviteAsked.Add(game.Id);
        if (title is null)
        {
            if (!s.PoolOptOut.Contains(game.Id)) s.PoolOptOut.Add(game.Id);
            SaveSettings();
            Log.Info($"Havuza katkı istenmedi: {game.Title}.");
            return;
        }
        s.PoolOptOut.Remove(game.Id);
        var named = GameIdentity.Create(title, "elle", game.StoreId);
        if (named is not null && named.Id != game.Id) s.PoolNames[game.Id] = named.Title;
        else s.PoolNames.Remove(game.Id);
        s.SharePoolLines = true;
        var final = named ?? game;
        Log.Info($"Havuza katkı açıldı: {final.Title} → {final.Id}");
        SelectPoolGame(final.Title);
        Status($"Teşekkürler! {final.Title} seçildi; çevrilen yeni satırlar topluluk havuzuna gidecek, her gece hazır yamaya eklenir.", overlaySeconds: 4);
    }

    /// <summary>
    /// Havuza katkı verilen oyunu etkin profilin seçili oyunu yapar (ana sayfadaki Hazır Yama Seç'te görünür);
    /// bu adla hazır yama varsa o bağlanır.
    /// </summary>
    private (GameIdentity? Game, PackEntry? Pack) SelectPoolGame(string title)
    {
        var profile = Settings.ActiveProfile;
        if (string.Equals(profile.ManualGame, title, StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(profile.PackPath))
            return (GameIdentity.Create(title, "elle", null), null);
        var r = AddManualGame(profile, title);
        PacksChanged?.Invoke();
        return r;
    }

    /// <summary>Profilin elle yazılan oyunu (PS5 profilinde 8 saat geçerli).</summary>
    public static GameIdentity? ManualIdentity(GameProfile p) =>
        GameIdentity.Manual(p.ManualGame, p.ManualGameSince, p.Id == GameDetection.ConsoleProfileId, DateTime.UtcNow);

    /// <summary>
    /// "Yeni oyun ekle": oyunun adını profile yazar; bu adla hazır yama varsa bağlanır, yoksa profilin yaması
    /// kaldırılır (başka oyunun yaması karışmasın) ve yeni satırlar bu adla topluluk havuzuna gider.
    /// </summary>
    public (GameIdentity? Game, PackEntry? Pack) AddManualGame(GameProfile profile, string title)
    {
        var game = GameIdentity.Create(title, "elle", null);
        if (game is null) return (null, null);
        profile.ManualGame = game.Title;
        profile.ManualGameSince = DateTime.UtcNow;
        RefreshPacks();
        var pack = PackCatalog.Match(AvailablePacks, game.Title, null);
        AttachPack(profile, pack?.Path);
        Log.Info($"Yeni oyun eklendi: {game.Title} → {game.Id}" + (pack is null ? "" : $" (hazır yama: {pack.GameTitle})"));
        return (game, pack);
    }

    private PackStore? _store;
    /// <summary>Hazır yamaları GitHub'daki yama deposundan indiren servis.</summary>
    public PackStore Store => _store ??= new PackStore(OwnPackFolder);
    private readonly SemaphoreSlim _packSyncWake = new(0, 1);

    /// <summary>Eşitleme durumu değişti (başladı, ilerledi, bitti).</summary>
    public event Action? PackSyncChanged;
    /// <summary>İndirilen yama ve yüzdesi (indirme sürerken).</summary>
    public (string Title, int Percent)? PackSyncProgress { get; private set; }

    /// <summary>Yama deposunun kendiliğinden taranma aralığı: kullanıcı düğmeye basmasa da güncellemeler gelsin.</summary>
    private static readonly TimeSpan PackSyncInterval = TimeSpan.FromHours(3);

    private async Task PackSyncLoopAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(10));
        while (true)
        {
            bool busy = IsActive || LiveRunning || RemotePlay.Streaming;
            var wait = PackSyncInterval;
            if (busy) wait = TimeSpan.FromMinutes(2); // oyun bitince denensin
            else
            {
                var r = await SyncPacksAsync(manual: false);
                if (!r.Ok) wait = TimeSpan.FromMinutes(30);
            }
            await _packSyncWake.WaitAsync(wait);
        }
    }

    /// <summary>
    /// Yama deposuyla eşitler. Kendiliğinden çağrıldıysa oyun sırasında hiçbir şey indirmez; "Yamaları Tara ve
    /// Güncelle" düğmesi (manual) her zaman indirir.
    /// </summary>
    public async Task<PackSyncResult> SyncPacksAsync(bool manual)
    {
        if (!manual && (IsActive || LiveRunning || RemotePlay.Streaming))
            return new PackSyncResult(false, [], [], [], "Oyun sürerken yamalar indirilmez.");
        var loadedId = Packs.LoadedPath is { } lp ? Path.GetFileName(lp) : null;
        var progress = new Progress<(string Title, int Percent)>(p =>
        {
            PackSyncProgress = p;
            PackSyncChanged?.Invoke();
        });
        PackSyncChanged?.Invoke();
        PackSyncResult result;
        try { result = await Task.Run(() => Store.SyncAsync(progress, CancellationToken.None)); }
        catch (Exception e)
        {
            Log.Error("Hazır yama deposu", e);
            result = new PackSyncResult(false, [], [], [], "Hazır yamalar denetlenemedi: " + e.Message);
        }
        PackSyncProgress = null;
        if (result.Changed || manual || !result.Ok) Log.Info(result.Message);
        if (result.Changed)
        {
            await _ui.InvokeAsync(() =>
            {
                RefreshPacks();
                BuildPackIndex();
                // Kullanımdaki yama güncellendiyse yenisi yüklenir.
                var active = Settings.ActiveProfile.PackPath;
                if (!string.IsNullOrWhiteSpace(active) && (Packs.LoadedPath is null || string.Equals(Path.GetFileName(active), loadedId, StringComparison.OrdinalIgnoreCase)))
                    LoadPack();
            });
        }
        await _ui.InvokeAsync(() => PackSyncChanged?.Invoke());
        return result;
    }

    // ===================== Otomatik güncelleme =====================

    /// <summary>GitHub'a "yeni sürüm var mı" yoklamasının aralığı (yoklama çok hafiftir, bkz. Updater.HasNewReleaseAsync).</summary>
    private static readonly TimeSpan UpdateProbeInterval = TimeSpan.FromMinutes(2);
    private bool _updateApplying;
    private readonly SemaphoreSlim _updateWake = new(0, 1);
    private DateTime _lastProbe = DateTime.MinValue;

    /// <summary>Pencere öne gelince hemen bir yoklama yapılsın (en çok yarım dakikada bir).</summary>
    public void WakeUpdateCheck()
    {
        if (DateTime.UtcNow - _lastProbe < TimeSpan.FromSeconds(30)) return;
        try { if (_updateWake.CurrentCount == 0) _updateWake.Release(); }
        catch (SemaphoreFullException) { }
    }

    /// <summary>
    /// Açılıştan kısa süre sonra denetler, sonra 2 dakikada bir (ve pencere öne gelince) GitHub'a hafifçe "yeni sürüm
    /// var mı" diye sorar; varsa indirir. İndirilen sürüm, çeviri
    /// kullanılmıyorken kendiliğinden kurulur; uygulama kaldığı gibi (pencere açık ya da tepside) yeniden açılır.
    /// Kullanıcı yeniden başlatmak ya da "güncellemeleri denetle"ye basmak zorunda kalmaz.
    /// </summary>
    private async Task UpdateLoopAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(8));
        while (true)
        {
            try
            {
                // Oyun sırasında (çeviri ya da PS5 yayını açıkken) yalnız yoklanır ve haber verilir; indirme ve kurulum
                // oyun bitince yapılır.
                bool busy = IsActive || LiveRunning || RemotePlay.Streaming;
                if (!Updater.UpdateFound)
                {
                    _lastProbe = DateTime.UtcNow;
                    bool newer = await Updater.HasNewReleaseAsync();
                    // 3 ya da daha çok sürüm gerideyse güncelleme zorunludur: çeviri durur, ekranın ortasında
                    // güncelleme penceresi açılır; indirme ve kurulum o pencereden yapılır.
                    if (newer && Updater.MustUpdate && !UpdateRequired)
                    {
                        Log.Info($"Zorunlu güncelleme: {Updater.CurrentVersion} sürümü {Updater.AnnouncedVersion} sürümünün {Updater.ReleasesBehind} sürüm gerisinde.");
                        await _ui.InvokeAsync(() =>
                        {
                            UpdateRequired = true;
                            StopAll();
                            StateChanged?.Invoke();
                            ForcedUpdate?.Invoke();
                        });
                    }
                    else if (newer && !busy && !UpdateRequired)
                    {
                        var msg = await Updater.CheckAndDownloadAsync();
                        if (Updater.UpdateFound) Log.Info(msg);
                    }
                }
                if (Updater.UpdateReady) await _ui.InvokeAsync(TryApplyUpdate);
            }
            catch (Exception e)
            {
                Log.Error("Otomatik güncelleme", e);
            }
            // Güncelleme hazırsa oyun bitene kadar yarım dakikada bir bakılır; yoksa 2 dakika (ya da pencere öne gelene dek) beklenir.
            await _updateWake.WaitAsync(Updater.UpdateReady ? TimeSpan.FromSeconds(30) : UpdateProbeInterval);
        }
    }

    /// <summary>
    /// Kullanıcı karttan "Şimdi indir ve kur"a bastı: oyun sürse bile indirilir ve kurulur (uygulama yeniden açılır).
    /// </summary>
    public async void InstallUpdateNow()
    {
        try
        {
            if (!Updater.UpdateReady)
            {
                Status("Güncelleme indiriliyor…");
                var msg = await Task.Run(Updater.CheckAndDownloadAsync);
                if (!Updater.UpdateReady) { Status(msg, overlaySeconds: 5); return; }
            }
            bool visible = System.Windows.Application.Current?.Windows.OfType<UI.MainWindow>().Any(w => w.IsVisible) == true;
            SaveSettings();
            Updater.ApplyAndRestart(visible ? new[] { Updater.UpdatedArg } : new[] { Updater.UpdatedArg, Updater.BackgroundArg });
        }
        catch (Exception e)
        {
            Log.Error("Güncelleme kurulumu", e);
            Status("Güncelleme kurulamadı: " + e.Message, overlaySeconds: 5);
        }
    }

    /// <summary>
    /// Zorunlu güncelleme penceresinden: indirir (ilerleme <see cref="Updater.DownloadProgress"/>) ve kurup yeniden
    /// açar. Başarılıysa uygulama kapanır; olmazsa kullanıcıya gösterilecek hata metni döner.
    /// </summary>
    public async Task<string?> ForceUpdateAsync()
    {
        try
        {
            if (!Updater.UpdateReady)
            {
                var msg = await Task.Run(Updater.CheckAndDownloadAsync);
                if (!Updater.UpdateReady) return msg;
            }
            _updateApplying = true;
            StopAll();
            SaveSettings();
            Updater.ApplyAndRestart(Updater.UpdatedArg);
            return null;
        }
        catch (Exception e)
        {
            Log.Error("Zorunlu güncelleme", e);
            _updateApplying = false;
            return "Güncelleme kurulamadı: " + e.Message;
        }
    }

    /// <summary>Çeviri ya da PS5 yayını sürmüyorsa güncellemeyi kurar (UI iş parçacığında). Kurmaya başladıysa true.</summary>
    private bool TryApplyUpdate()
    {
        if (_updateApplying) return true;
        if (IsActive || LiveRunning || RemotePlay.Streaming) return false;
        _updateApplying = true;
        var version = Updater.PendingVersion;
        bool visible = System.Windows.Application.Current?.Windows.OfType<UI.MainWindow>().Any(w => w.IsVisible) == true;
        Log.Info($"Yeni sürüm {version} kendiliğinden kuruluyor.");
        Status($"Oyun Çevirmen {version} sürümüne güncelleniyor; birkaç saniye içinde yeniden açılacak.", overlaySeconds: 5);
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(4));
            await _ui.InvokeAsync(() =>
            {
                // Bu arada çeviri başlatıldıysa güncelleme sonraya kalır.
                if (IsActive || LiveRunning || RemotePlay.Streaming) { _updateApplying = false; return; }
                try
                {
                    SaveSettings();
                    var args = visible ? new[] { Updater.UpdatedArg } : new[] { Updater.UpdatedArg, Updater.BackgroundArg };
                    Updater.ApplyAndRestart(args);
                }
                catch (Exception e)
                {
                    Log.Error("Güncelleme kurulumu", e);
                    _updateApplying = false;
                }
            });
        });
        return true;
    }

    // ===================== Ayarlar =====================

    public TranslatorOptions Options => _options;

    private void RefreshOptions()
    {
        var s = Settings;
        if (_options is not null && _options.GeminiModel != s.GeminiModel) Gemini?.ResetModelChoice();
        _options = new TranslatorOptions
        {
            GeminiApiKey = Secrets.Unprotect(s.GeminiApiKeyProtected),
            GeminiModel = s.GeminiModel,
            GeminiMinIntervalMs = s.GeminiMinIntervalMs,
            OpenAiUrl = s.OpenAiUrl,
            OpenAiModel = s.OpenAiModel,
            MyMemoryEmail = s.MyMemoryEmail,
            OpenAiKey = Secrets.Unprotect(s.OpenAiKeyProtected),
        };
    }

    /// <summary>Ayarlar değişti: kaydet ve etkilenen parçaları yenile.</summary>
    /// <summary>Sınama kipleri: ayarlar diske yazılmaz.</summary>
    public bool SaveSettingsDisabled { get; set; }

    public void SaveSettings(bool reapplyHotkeys = false)
    {
        try { if (!SaveSettingsDisabled) SettingsStore.Save(Settings); }
        catch (Exception e) { Log.Error("Ayarlar kaydedilemedi", e); Status("Ayarlar kaydedilemedi: " + e.Message); }
        RefreshOptions();
        _windowCache = default;
        if (reapplyHotkeys) RegisterHotkeys();
        ApplyServer();
        ApplyStreamOverlay();
        Overlay.SetTarget(DefaultTarget().Bounds);
        ApplySubtitleWindow();
    }

    // ===================== Ayrı altyazı penceresi =====================

    /// <summary>Ayrı altyazı penceresi (ikinci monitör, kasa ekranı). Ayarda kapalıysa null.</summary>
    public SubtitleWindow? SubtitleWin { get; private set; }

    /// <summary>Altyazı penceresi taşındı ya da boyutlandı (harita yenilensin).</summary>
    public event Action? SubtitleWindowPlaced;

    /// <summary>Ayara göre altyazı penceresini açar, kapatır ya da görünümünü yeniler.</summary>
    private bool _subtitleStateHooked;

    public void ApplySubtitleWindow()
    {
        if (!Settings.SubtitleWindow.Enabled)
        {
            if (SubtitleWin is null) return;
            SubtitleWin.Close();
            SubtitleWin = null;
            Overlay?.RefreshSubtitle();
            return;
        }
        if (SubtitleWin is null)
        {
            SubtitleWin = new SubtitleWindow(() => Settings, Hub, () => IsActive || LiveRunning, () => IsActive || LiveRunning ? Overlay?.Target : null);
            if (!_subtitleStateHooked)
            {
                // Çeviri açılıp kapandıkça pencere görünür/görünmez olsun.
                _subtitleStateHooked = true;
                StateChanged += () => { if (SubtitleWin is { } w) w.Dispatcher.InvokeAsync(w.Update); };
            }
            SubtitleWin.Placed += () =>
            {
                try { SettingsStore.Save(Settings); }
                catch (Exception e) { Log.Error("Ayarlar kaydedilemedi", e); }
                SubtitleWindowPlaced?.Invoke();
            };
            SubtitleWin.Show();
            Overlay?.RefreshSubtitle();
        }
        else
        {
            SubtitleWin.ApplyPlacement();
            SubtitleWin.ApplyStyle();
            SubtitleWin.Update();
        }
    }

    public void RegisterHotkeys()
    {
        if (Hotkeys is null) return;
        Hotkeys.UnregisterAll();
        var s = Settings;
        var errors = new List<string>();
        void Reg(string g, Action a)
        {
            var err = Hotkeys.Register(g, a);
            if (err is not null) errors.Add(err);
        }
        Reg(s.HotkeyScreen, () => _ = ToggleScreenAsync());
        Reg(s.HotkeyLive, ToggleLive);
        Reg(s.HotkeyLiveScreen, ToggleLiveScreen);
        Reg(s.HotkeySelectRegion, () => _ = SelectRegionAsync());
        Reg(s.HotkeyToggleOverlay, ToggleOverlayVisible);
        Reg(s.HotkeyVision, () => _ = VisionAsync());
        Reg(s.HotkeyShowOriginal, ShowOriginalHeld);
        _subtitleKeys.Clear(); // UnregisterAll hepsini kaldırdı
        HotkeyErrors = errors;
        foreach (var e in errors) Status("Kısayol: " + e);
        ApplySubtitleHotkeys();
    }

    private System.Windows.Threading.DispatcherTimer? _originalTimer;

    /// <summary>
    /// "Aslını göster": kısayol basılı tutulduğu sürece Türkçe örtü kalkar, oyunun İngilizcesi görünür; bırakınca geri
    /// gelir. Tuşun bırakıldığı okunamazsa 3 saniye sonra kendiliğinden geri gelir.
    /// </summary>
    private void ShowOriginalHeld()
    {
        ForEachOverlay(o => o.SetCoversHidden(true));
        HotkeyManager.TryParse(Settings.HotkeyShowOriginal, out _, out var vk);
        var since = DateTime.UtcNow;
        _originalTimer?.Stop();
        _originalTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _originalTimer.Tick += (_, _) =>
        {
            bool held = vk != 0 && (Win32.GetAsyncKeyState((int)vk) & 0x8000) != 0;
            if (held && DateTime.UtcNow - since < TimeSpan.FromSeconds(30)) return;
            if (vk == 0 && DateTime.UtcNow - since < TimeSpan.FromSeconds(3)) return;
            _originalTimer?.Stop();
            ForEachOverlay(o => o.SetCoversHidden(false));
        };
        _originalTimer.Start();
    }

    private readonly List<int> _subtitleKeys = new();

    /// <summary>
    /// Altyazı boyut/konum kısayolları yalnız canlı altyazı açıkken kayıtlıdır: Ctrl+Shift+ok gibi tuşlar sistem
    /// genelinde alınınca başka programlarda (metin düzenleyiciler) çalışmaz olur, gereksiz yere tutulmasın.
    /// </summary>
    private void ApplySubtitleHotkeys()
    {
        if (Hotkeys is null) return;
        foreach (var id in _subtitleKeys) Hotkeys.Unregister(id);
        _subtitleKeys.Clear();
        if (!LiveRunning) return;
        var s = Settings;
        void Reg(string g, Action a)
        {
            var err = Hotkeys.Register(g, a, out var id);
            if (id != 0) _subtitleKeys.Add(id);
            if (err is not null) Status("Kısayol: " + err);
        }
        Reg(s.HotkeySubtitleBigger, () => AdjustSubtitle(+0.1, 0));
        Reg(s.HotkeySubtitleSmaller, () => AdjustSubtitle(-0.1, 0));
        Reg(s.HotkeySubtitleUp, () => AdjustSubtitle(0, +2));
        Reg(s.HotkeySubtitleDown, () => AdjustSubtitle(0, -2));
    }

    public void ApplyServer()
    {
        var s = Settings;
        if (s.ServerEnabled)
        {
            if (!Server.IsRunning || Server.Port != s.ServerPort)
            {
                if (!Server.Start(s.ServerPort)) Status("İkinci ekran sunucusu başlatılamadı: " + Server.LastError);
            }
        }
        else if (Server.IsRunning)
        {
            Server.Stop();
        }
    }

    // ===================== Hazır yamalar =====================

    /// <summary>Kendi yama klasörümüz (kullanıcının eklediği dosyalar buraya kopyalanır).</summary>
    public static string OwnPackFolder => Path.Combine(SettingsStore.DataDirectory, "yamalar");

    /// <summary>Taranan klasör: yalnız kendi klasörümüz (yamalar GitHub'daki yama deposundan buraya iner).</summary>
    public static IEnumerable<(string Folder, string Origin)> PackFolders =>
    [
        (OwnPackFolder, "Oyun Çevirmen"),
    ];

    public IReadOnlyList<PackEntry> AvailablePacks { get; private set; } = Array.Empty<PackEntry>();

    /// <summary>Yüklü yama değişti (yükleme bitti ya da kaldırıldı).</summary>
    public event Action? PacksChanged;

    public IReadOnlyList<PackEntry> RefreshPacks()
    {
        try { AvailablePacks = PackCatalog.Scan(PackFolders); }
        catch (Exception e) { Log.Error("Yama taraması", e); }
        // Profillerde eski klasördeki (ör. GameTranslator) yama yolu kayıtlıysa bizim klasördeki aynı yamaya bağlanır.
        bool moved = false;
        foreach (var profile in Settings.Profiles)
        {
            if (string.IsNullOrWhiteSpace(profile.PackPath)) continue;
            var resolved = PackCatalog.ResolvePath(profile.PackPath, AvailablePacks);
            if (resolved is not null && !string.Equals(resolved, profile.PackPath, StringComparison.OrdinalIgnoreCase))
            {
                profile.PackPath = resolved;
                moved = true;
            }
        }
        if (moved) SaveSettings();
        // Yeni yama eklendi ya da silindi: oyun tanıma dizini de yenilensin.
        if (_packIndex is { } idx && idx.PackCount != AvailablePacks.Count(p => !p.IsPool)) BuildPackIndex();
        return AvailablePacks;
    }

    private int _packLoadId;

    // ===================== Altyazıdan oyun tanıma =====================

    private PackIndex? _packIndex;
    private readonly PackDetector _packDetector = new();
    private int _packIndexBuilding;

    /// <summary>Yama dizinleri (anahtar özetleri) burada tutulur.</summary>
    public static string PackIndexFolder => Path.Combine(SettingsStore.DataDirectory, "yama-dizini");

    /// <summary>Bilgisayardaki yamaların dizinini arka planda kurar (ilk seferde birkaç saniye, sonra diskten anında).</summary>
    public void BuildPackIndex()
    {
        if (Interlocked.Exchange(ref _packIndexBuilding, 1) == 1) return;
        _ = Task.Run(() =>
        {
            try
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var packs = AvailablePacks.Count > 0 ? AvailablePacks : RefreshPacks();
                var index = PackIndex.Build(packs, PackIndexFolder, (path, e) => Log.Error("Yama dizini: " + Path.GetFileName(path), e));
                _packIndex = index;
                GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
                Log.Info($"Hazır yama dizini hazır: {index.PackCount} yama, {index.KeyCount:N0} satır ({clock.ElapsedMilliseconds} ms).");
            }
            catch (Exception e) { Log.Error("Yama dizini", e); }
            finally { Interlocked.Exchange(ref _packIndexBuilding, 0); }
        });
    }

    /// <summary>
    /// Okunan yazıyı yama dizininde arar. Birkaç cümle aynı oyunun yamasında bulununca o yama etkin profile bağlanıp
    /// yüklenir: oyun programı tanınamasa da (PS5, Remote Play) hazır çeviri kullanılır.
    /// </summary>
    private void ObserveForGame(string text)
    {
        var s = Settings;
        if (!s.UsePacks || !s.AutoSelectPack || _packIndex is not { } index) return;
        // Oyun exe'den tanındıysa altyazı tahmini başka oyunun yamasını bağlamasın (Tomb Raider'a GTA 6 yaması).
        if (!GameDetection.MayGuessPackFromText(s.ActiveProfile)) return;
        try
        {
            var hits = index.Find(text);
            var pick = _packDetector.Feed(text, hits, s.ActiveProfile.PackPath);
            if (pick is null) return;
            // Oyun PSN'den ya da programından tanındıysa altyazı tahmini başka oyunun yamasına geçirmesin
            // (GTA VI oynarken birkaç ortak cümle yüzünden Call of Duty: Modern Warfare (2019) yamasına geçiyordu).
            if (Games?.CurrentIdentity is { } known && !PackCatalog.SameGame(pick.GameTitle, null, known.Title))
            {
                Log.Info($"Altyazı {pick.GameTitle} yamasına benziyor ama oyun {known.Title} olarak tanındı; yama değiştirilmedi.");
                return;
            }
            _ui.BeginInvoke(() =>
            {
                var profile = Settings.ActiveProfile;
                if (string.Equals(profile.PackPath, pick.Path, StringComparison.OrdinalIgnoreCase)) return;
                profile.PackPath = pick.Path;
                SaveSettings();
                LoadPack();
                Log.Info($"Oyun altyazıdan tanındı: {pick.GameTitle} (profil: {profile.Name}).");
                Status($"Oyun tanındı: {pick.GameTitle}. Hazır çeviri kullanılıyor; yerel çeviri yalnız yamada olmayan satırlarda.", overlaySeconds: 6);
            });
        }
        catch (Exception e) { Log.Error("Oyun tanıma", e); }
    }

    /// <summary>Yüklü hazır yamanın oyunu (altyazı kutusundaki "Hazır yama" etiketi ve ikonu için); yoksa null.</summary>
    public Overlay.PackTag? CurrentPackTag()
    {
        if (Packs.LoadedPath is not { } path) return null;
        var name = Path.GetFileName(path);
        var id = name.EndsWith(".json.gz", StringComparison.OrdinalIgnoreCase) ? name[..^8] : Path.GetFileNameWithoutExtension(name);
        var title = PackEntry.CleanTitle(Packs.Title);
        return new Overlay.PackTag(id, title.Length > 0 ? title : id);
    }

    /// <summary>Etkin profilin yamasını arka planda yükler (büyük yamalar pencereyi dondurmasın).</summary>
    public string LoadPack()
    {
        var path = Settings.ActiveProfile.PackPath;
        var id = Interlocked.Increment(ref _packLoadId);
        if (string.IsNullOrWhiteSpace(path))
        {
            Packs.Unload();
            PacksChanged?.Invoke();
            return "Bu oyuna bağlı hazır yama yok.";
        }
        if (!File.Exists(path))
        {
            Packs.Unload();
            PacksChanged?.Invoke();
            return "Bağlı yama dosyası bulunamadı: " + Path.GetFileName(path);
        }
        if (AvailablePacks.Count == 0) RefreshPacks();
        var entry = AvailablePacks.FirstOrDefault(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase));
        var extras = entry is null ? Array.Empty<string>() : PackCatalog.PoolsFor(AvailablePacks, entry).Select(p => p.Path).ToArray();
        _ = Task.Run(() =>
        {
            string msg;
            try
            {
                Packs.Load(path, extras);
                msg = $"Hazır yama yüklendi: {Packs.Title} ({Packs.Count:N0} satır{(Packs.ExtraCount > 0 ? $", {Packs.ExtraCount:N0} ek satır dahil" : "")}).";
            }
            catch (Exception e)
            {
                Packs.Unload();
                Log.Error("Paket", e);
                msg = "Yama yüklenemedi: " + e.Message;
            }
            if (id != _packLoadId) return;
            _ui.InvokeAsync(() => PacksChanged?.Invoke());
            Status(msg);
        });
        return "Hazır yama yükleniyor: " + (entry?.GameTitle ?? Path.GetFileName(path)) + "…";
    }

    /// <summary>Yamayı profile bağlar; profil etkinse hemen yükler.</summary>
    public string AttachPack(GameProfile profile, string? path)
    {
        profile.PackPath = string.IsNullOrWhiteSpace(path) ? null : path;
        SaveSettings();
        if (profile.Id == Settings.ActiveProfileId) return LoadPack();
        return path is null ? "Yama kaldırıldı." : "Yama bağlandı; bu oyun açılınca yüklenecek.";
    }

    /// <summary>Profilin yaması yoksa ada/programa göre uygun yamayı bulup bağlar.</summary>
    public PackEntry? AutoAttachPack(GameProfile profile, string? process, string? productName, GameIdentity? identity = null)
    {
        if (!Settings.AutoSelectPack) return null;
        // Profile bağlı yama yalnız topluluk havuzuysa (pool-…), o oyunun tam yaması çıkınca ona geçilir.
        var current = profile.PackPath;
        bool onPool = !string.IsNullOrWhiteSpace(current) && Path.GetFileName(current).StartsWith("pool-", StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(current) && !onPool) return null;
        RefreshPacks();
        IReadOnlyList<PackEntry> candidates = onPool ? AvailablePacks.Where(p => !p.IsPool).ToList() : AvailablePacks;
        var match = (identity is null ? null : PackCatalog.Match(candidates, identity.Title, process))
                    ?? PackCatalog.Match(candidates, productName ?? profile.Name, process)
                    ?? PackCatalog.Match(candidates, profile.Name, process);
        if (match is null) return null;
        if (onPool)
        {
            var pool = AvailablePacks.FirstOrDefault(p => string.Equals(p.Path, current, StringComparison.OrdinalIgnoreCase));
            if (pool is null || !PackCatalog.SameGame(match.GameTitle, match.Id, pool.GameTitle)) return null;
            Log.Info($"Topluluk havuzundan tam yamaya geçildi: {match.GameTitle}");
        }
        profile.PackPath = match.Path;
        SaveSettings();
        return match;
    }

    /// <summary>PS5'te açık oyun değişince PS5 profiline o oyunun hazır yamasını bağlar (bulunursa) ve yükler.</summary>
    public PackEntry? AttachConsolePack(GameIdentity game)
    {
        if (!Settings.AutoSelectPack) return null;
        var profile = Settings.ActiveProfile;
        RefreshPacks();
        var match = PackCatalog.Match(AvailablePacks, game.Title, null);
        if (match is null)
        {
            // Yeni oyunun yaması yok: önceki oyunun yaması ya da seçili oyunu kalmasın (yanlış oyundan "hazır çeviri" gelirdi).
            if (!string.IsNullOrWhiteSpace(profile.ManualGame) && !PackCatalog.SameGame(profile.ManualGame, null, game.Title))
            {
                profile.ManualGame = null;
                profile.ManualGameSince = null;
                SaveSettings();
                PacksChanged?.Invoke();
            }
            if (!string.IsNullOrWhiteSpace(profile.PackPath))
            {
                profile.PackPath = null;
                SaveSettings();
                LoadPack();
                Log.Info($"PS5'te {game.Title} açık; hazır yaması yok, önceki oyunun yaması çıkarıldı.");
            }
            return null;
        }
        if (string.Equals(match.Path, profile.PackPath, StringComparison.OrdinalIgnoreCase)) return null;
        profile.PackPath = match.Path;
        profile.ManualGame = null;
        profile.ManualGameSince = null;
        SaveSettings();
        LoadPack();
        return match;
    }

    public void SwitchProfile(string id)
    {
        if (Settings.Profiles.All(p => p.Id != id)) return;
        Settings.ActiveProfileId = id;
        SaveSettings();
        // Başka oyuna geçildi: tanınmayan oyun sorusu yeni oyun için yeniden sorulabilir.
        _unknownInviteAsked = false;
        _unknownLines = 0;
        var msg = LoadPack();
        Status($"Profil: {Settings.ActiveProfile.Name}. {msg}");
    }

    // ===================== Hedef ve yakalama =====================

    public CaptureTarget DefaultTarget()
    {
        var monitors = ScreenCapture.Monitors();
        var m = monitors[Math.Clamp(Settings.MonitorIndex, 0, monitors.Count - 1)];
        return new CaptureTarget(m.Name, m.Bounds, IntPtr.Zero);
    }

    /// <summary>Ayarlara göre yakalanacak ekran ya da pencere. Pencere bulunamazsa hata metniyle null.</summary>
    /// <summary>
    /// PS5 görüntüsü gizli yayın penceresinden okunuyor: oyun bilgisayar ekranında değil, TV'de. Bu durumda katman o
    /// pencereyi izlemez; pencere ekran dışına taşınıp chiaki onu ara ara ekrana geri getirdikçe çeviri kutuları
    /// masaüstünde farklı yerlerde yanıp sönüyordu. Katman ana ekranda kalır, oyunun üstüne yapışık kutu çizilmez
    /// (çeviri ayrı pencerede, TV/telefon sayfasında ve keyer çıkışında görünür).
    /// </summary>
    private bool HiddenStream(CaptureTarget t) => t.Feed is not null
        || (t.Window != IntPtr.Zero && RemotePlay is { StreamHidden: true } rp && t.Window == rp.Window);

    private RECT OverlayBounds(CaptureTarget t) => HiddenStream(t) ? DefaultTarget().Bounds : t.Bounds;

    /// <summary>Canlı altyazı döngüsünün son hedefi gizli PS5 penceresi mi.</summary>
    private volatile bool _liveHiddenStream;

#if DEBUG
    /// <summary>Yalnız deneme kipleri: pencere aramasının atladığı (kendi exe'mizden açılan) sahte oyun penceresini hedef yapar.</summary>
    internal void PinWindowForTest(string title, IntPtr hwnd) => _windowCache = (title, hwnd);
#endif

    public CaptureTarget? ResolveTarget(out string error)
    {
        error = "";
        var s = Settings;
        // Uygulama içi PS5 görüntüsü (DLL): kareler doğrudan gelir.
        if (RemotePlay is { NativeStreaming: true } nrp)
            return new CaptureTarget("PS5 (uygulama içi)", DefaultTarget().Bounds, IntPtr.Zero, nrp.Feed);
        // Uygulama içinden PS5 görüntüsü aktarılıyorsa kaynak her zaman o gizli yayın penceresidir.
        if (RemotePlay?.Window is { } rpw && rpw != IntPtr.Zero && Win32.IsWindow(rpw))
        {
            var r = Win32.ClientRectOnScreen(rpw);
            if (!r.IsEmpty) return new CaptureTarget("PS5 (uygulama içi)", r, rpw);
        }
        if (s.Source == CaptureSourceKind.Screen) return DefaultTarget();

        var title = s.ActiveProfile.WindowTitle is { Length: > 0 } pw ? pw : s.WindowTitle;
        if (string.IsNullOrWhiteSpace(title))
        {
            error = "Kaynak 'Pencere' ama pencere seçilmemiş. Ayarlar › Kaynak ve Okuma'dan pencereyi seçin.";
            return null;
        }
        IntPtr hwnd = _windowCache.Title == title && Win32.IsWindow(_windowCache.Handle) ? _windowCache.Handle : IntPtr.Zero;
        if (hwnd == IntPtr.Zero)
        {
            var w = ScreenCapture.FindWindow(title);
            if (w is null)
            {
                error = $"'{title}' penceresi bulunamadı. Uygulama (ör. PS Remote Play) açık mı?";
                return null;
            }
            hwnd = w.Handle;
            _windowCache = (title, hwnd);
        }
        if (Win32.IsIconic(hwnd))
        {
            error = "Pencere simge durumuna küçültülmüş; görüntü alınamıyor. Pencereyi açık tutun (arkada kalabilir).";
            return null;
        }
        var rect = Win32.ClientRectOnScreen(hwnd);
        if (rect.IsEmpty)
        {
            error = "Pencerenin boyutu alınamadı.";
            return null;
        }
        return new CaptureTarget(title, rect, hwnd);
    }

    // ===================== Yayın / uzaktan oynama uyumu =====================

    private DispatcherTimer? _streamTimer;
    private bool? _streamVisible;

    /// <summary>Ekranı yakalayıp başka cihaza ya da yayına gönderen programlar (çalışıyorlarsa katman onlarda görünsün).</summary>
    private static readonly string[] StreamingApps =
        ["parsecd", "sunshine", "obs64", "obs32", "obs", "Streamlabs OBS", "XSplit.Core", "PRISMLiveStudio", "nvstreamer", "RustDesk"];

    public static string? RunningStreamingApp()
    {
        foreach (var name in StreamingApps)
        {
            var found = System.Diagnostics.Process.GetProcessesByName(name);
            try { if (found.Length > 0) return name; }
            finally { foreach (var p in found) p.Dispose(); }
        }
        return null;
    }

    /// <summary>Ayara ve çalışan programlara göre katmanı ekran yakalamada görünür yapar ya da gizler.</summary>
    public void ApplyStreamOverlay()
    {
        if (Overlay is null) return;
        string? app = null;
        bool want = Settings.StreamOverlay switch
        {
            StreamOverlayMode.Always => true,
            StreamOverlayMode.Never => false,
            _ => (app = RunningStreamingApp()) is not null,
        };
        if (_streamVisible == want) return;
        _streamVisible = want;
        Overlay.SetVisibleToCapture(want);
        Log.Info(want
            ? $"Çeviriler ekran yakalayan programlarda da görünecek ({app ?? "ayar: her zaman"}); oyun kendi penceresinden okunacak."
            : "Çeviriler ekran yakalamadan gizli (yalnızca bu bilgisayarın ekranında).");
    }

    /// <summary>Son yakalamanın yolu (günlük ve tanılama için): "ekran", "pencere", "gizleyerek".</summary>
    public string LastCaptureMode { get; private set; } = "";

    /// <summary>
    /// Katmanı oyunun yerine taşır. Canlı döngü her karede çağırır; yer değişmediyse arayüz iş parçacığına hiç gidilmez
    /// (her karede arayüzü beklemek okumayı geciktiriyordu).
    /// </summary>
    private Task SetOverlayTargetAsync(RECT bounds)
    {
        var now = Overlay.Target;
        if (bounds.Left == now.Left && bounds.Top == now.Top && bounds.Width == now.Width && bounds.Height == now.Height)
            return Task.CompletedTask;
        return _ui.InvokeAsync(() => Overlay.SetTarget(bounds)).Task;
    }

    private async Task<Frame> CaptureAsync(CaptureTarget target, TextBox? region = null)
    {
        // Katman ekran yakalamada görünüyorsa (Parsec/OBS uyumu ya da eski Windows) kendi yazımızı okumamalıyız.
        // Katmanı gizlemek ekranı titretir (canlı çeviri saniyede birkaç kez okur), o yüzden sırayla:
        //  1) okunan alanda katmanda çizili bir şey yoksa ekranı olduğu gibi oku,
        //  2) alanın üstündeki pencereyi kendi içinden (PrintWindow) oku; katman o görüntüye girmez,
        //  3) ikisi de olmazsa katmanı yakalama anında çok kısa gizle.
        if (target.Feed is not null)
        {
            LastCaptureMode = "PS5";
            return await Task.Run(() => target.Feed.Latest(region)) ?? throw new InvalidOperationException("PS5 görüntüsü henüz gelmedi.");
        }
        // Pencere hedefinde önce GPU yolu (Windows.Graphics.Capture): pencere arkada kalsa da okunur, üstündeki
        // katmanımız görüntüye girmez, katmanı gizlemek gerekmez. Kare gelmezse (~150 ms) aşağıdaki eski yol çalışır.
        if (target.IsWindow && await Task.Run(() => WindowStream.TryCapture(target.Window)) is { } gpu)
        {
            LastCaptureMode = "pencere (GPU)";
            return region is { } gr ? gpu.Crop(gr) : gpu;
        }
        bool overlayInCapture = !Overlay.ExcludedFromCapture && !OverlayHidden;
        if (overlayInCapture)
        {
            if (target.IsWindow)
            {
                // Ekran dışındaki pencere (uygulama içi PS5 görüntüsü) için siyah kare de geçerli: ekrandan okunamaz.
                bool offScreen = !ScreenCapture.IsOnScreen(Win32.ClientRectOnScreen(target.Window));
                var direct = await Task.Run(() => ScreenCapture.TryPrintWindow(target.Window, allowBlank: offScreen));
                if (direct is not null)
                {
                    LastCaptureMode = "pencere";
                    return region is { } rr ? direct.Crop(rr) : direct;
                }
            }
            else
            {
                var area = AbsoluteArea(target.Bounds, region);
                var ours = await _ui.InvokeAsync(() => Overlay.ContentScreenRects());
                var hits = ours.Where(r => r.Intersects(area)).Select(r => r.Intersect(area)).ToList();
                if (hits.Count == 0)
                {
                    LastCaptureMode = "ekran";
                    return await Task.Run(() => ScreenCapture.CaptureScreen(area));
                }
                var composed = await Task.Run(() => CaptureUnderOverlay(area, hits));
                if (composed is not null)
                {
                    LastCaptureMode = "pencere";
                    return composed;
                }
            }
        }
        LastCaptureMode = overlayInCapture ? "gizleyerek" : "ekran";
        bool hide = overlayInCapture;
        if (hide)
        {
            await _ui.InvokeAsync(() => Overlay.Visibility = Visibility.Hidden);
            await Task.Delay(60);
        }
        try
        {
            return await Task.Run(() =>
            {
                if (region is { } r && !target.IsWindow)
                {
                    var b = target.Bounds;
                    var sub = new RECT(
                        b.Left + (int)(r.Left * b.Width), b.Top + (int)(r.Top * b.Height),
                        b.Left + (int)(r.Right * b.Width), b.Top + (int)(r.Bottom * b.Height));
                    return ScreenCapture.CaptureScreen(sub);
                }
                var frame = ScreenCapture.Capture(target);
                return region is { } rr ? frame.Crop(rr) : frame;
            });
        }
        finally
        {
            if (hide) await _ui.InvokeAsync(() => Overlay.Visibility = Visibility.Visible);
        }
    }

    /// <summary>Hedefin (ekran) içindeki oransal alanın ekrandaki mutlak dikdörtgeni.</summary>
    private static RECT AbsoluteArea(RECT b, TextBox? region) => region is { } r
        ? new RECT(b.Left + (int)(r.Left * b.Width), b.Top + (int)(r.Top * b.Height),
                   b.Left + (int)(r.Right * b.Width), b.Top + (int)(r.Bottom * b.Height))
        : b;

    /// <summary>
    /// Alanı katmanı gizlemeden okur: alanın üstündeki pencere PrintWindow ile alınır ve katmanın çizili olduğu yerler o
    /// pencerenin içinde kalıyorsa ekran görüntüsünün üstüne yapıştırılır. Olmuyorsa null.
    /// </summary>
    private static Frame? CaptureUnderOverlay(RECT area, IReadOnlyList<RECT> overlayParts)
    {
        var hwnd = ScreenCapture.TopWindowAt(area);
        if (hwnd == IntPtr.Zero) return null;
        var client = Win32.ClientRectOnScreen(hwnd);
        if (!overlayParts.All(client.Contains)) return null;
        var window = ScreenCapture.TryPrintWindow(hwnd);
        if (window is null || window.Width != client.Width || window.Height != client.Height) return null;
        var common = client.Intersect(area);
        if (common.IsEmpty) return null;
        if (common.Left == area.Left && common.Top == area.Top && common.Width == area.Width && common.Height == area.Height
            && area.Width == client.Width && area.Height == client.Height)
            return window;
        var frame = ScreenCapture.CaptureScreen(area);
        frame.Paste(window, common.Left - client.Left, common.Top - client.Top, common.Left - area.Left, common.Top - area.Top,
                    common.Width, common.Height);
        return frame;
    }

    private IOcrEngine GetOcr()
    {
        var s = Settings;
        var key = $"{s.Ocr}|{s.OcrLanguage}|{s.PaddleUseGpu}";
        if (_ocr is not null && key == _ocrKey) return _ocr;
        _ocrKey = key;
        if (s.Ocr == OcrEngineKind.Paddle && !_paddleBroken)
        {
            if (!PaddleOcr.ModelsPresent())
            {
                // Modeller (~15 MB) arka planda iner; o arada Windows OCR okur, inince kendiliğinden Paddle'a geçilir.
                EnsurePaddleModels();
                Log.Info("PaddleOCR modelleri henüz yok; inene kadar Windows OCR kullanılıyor.");
            }
            else if (Paddle.TryLoad(s.PaddleUseGpu, out var err))
            {
                _ocr = Paddle;
                return _ocr;
            }
            else
            {
                Log.Info("PaddleOCR açılamadı, Windows OCR'a geçildi: " + err);
                Status("PaddleOCR açılamadı, yedek olarak Windows OCR kullanılıyor.", 6);
            }
        }
        var windows = WindowsOcr.Create(s.OcrLanguage);
        if (windows is not null) return _ocr = windows;
        // Windows'ta İngilizce OCR dili yoksa (Windows seçili olsa bile) Paddle'ı dene.
        if (!_paddleBroken && PaddleOcr.ModelsPresent() && Paddle.TryLoad(s.PaddleUseGpu, out _)) return _ocr = Paddle;
        throw new InvalidOperationException("Yazı okuyucu açılamadı: PaddleOCR modelleri yok ve Windows'ta OCR dili yüklü değil. Kurulum Rehberi'nden birini kurun.");
    }

    /// <summary>PaddleOCR bu oturumda okurken hata verdiyse true: kalan oturumda Windows OCR kullanılır.</summary>
    private bool _paddleBroken;
    private int _paddleDownloading;

    /// <summary>PaddleOCR modelleri yoksa arka planda indirir (bir kez); inince okuyucu Paddle'a geçer.</summary>
    public void EnsurePaddleModels()
    {
        if (PaddleOcr.ModelsPresent() || Interlocked.Exchange(ref _paddleDownloading, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await PaddleOcr.DownloadAsync(new Progress<string>(m => Log.Info(m)), CancellationToken.None);
                ResetOcr();
                Log.Info("PaddleOCR modelleri indirildi; yazılar artık PaddleOCR ile okunacak.");
            }
            catch (Exception e)
            {
                Log.Error("PaddleOCR modelleri indirilemedi (Windows OCR ile devam)", e);
            }
            finally { Interlocked.Exchange(ref _paddleDownloading, 0); }
        });
    }

    public void ResetOcr()
    {
        _ocr = null;
        _ocrKey = "";
    }

    private async Task<OcrReading> ReadAsync(Frame frame, CancellationToken ct)
    {
        await _ocrGate.WaitAsync(ct);
        try
        {
            var ocr = GetOcr();
            try
            {
                return await ocr.ReadAsync(frame, ct);
            }
            catch (Exception e) when (ocr is PaddleOcr && e is not OperationCanceledException)
            {
                // Paddle okurken çöktü (ekran kartı sürücüsü vb.): bu oturumda yedek Windows OCR ile devam et.
                Log.Error("PaddleOCR okuma hatası, Windows OCR'a geçildi", e);
                _paddleBroken = true;
                ResetOcr();
                Status("PaddleOCR hata verdi, yedek olarak Windows OCR kullanılıyor.", 6);
                return await GetOcr().ReadAsync(frame, ct);
            }
        }
        finally
        {
            _ocrGate.Release();
        }
    }

    // ===================== F9: Ekranı çevir =====================

    public async Task ToggleScreenAsync()
    {
        if (ScreenShown || _screenCts is not null || LiveScreenRunning)
        {
            ClearScreen();
            StopLiveScreen();
            return;
        }
        if (!Allowed()) return;
        if (Settings.ScreenContinuous)
        {
            // Sürekli mod: ekran değiştikçe (menüler, diyaloglar, envanter) yeni yazılar da çevrilir.
            StartLiveScreen();
            return;
        }
        var cts = new CancellationTokenSource();
        _screenCts = cts;
        try
        {
            var target = ResolveTarget(out var error);
            if (target is null)
            {
                Status(error, 6);
                return;
            }
            Overlay.SetTarget(target.Bounds);
            Overlay.ShowStatus("Ekran okunuyor…", 0);
            var frame = await CaptureAsync(target);
            var reading = await ReadAsync(frame, cts.Token);
            var all = ScreenGrouper.Group(reading, int.MaxValue);
            var groups = ScreenGroups(all);
            Log.Info($"Ekranı çevir ({target.Name}, {frame.Width}x{frame.Height}): {reading.Lines.Count} satır okundu, {all.Count} yazı grubu, {groups.Count} çevrilecek.");
            if (groups.Count == 0)
            {
                Overlay.ShowStatus(all.Count > 0 ? "Ekranda çevrilecek konuşma ya da görev yazısı yok." : "Ekranda çevrilecek yazı bulunamadı.", 5);
                return;
            }
            ScreenShown = true;
            StateChanged?.Invoke();
            Overlay.ShowStatus($"Çevriliyor… ({groups.Count} yazı)", 0);
            await TranslateGroupsAsync(groups, "ekran", cts.Token);
            if (cts.IsCancellationRequested) return;
            Overlay.ShowStatus($"Çeviri hazır. Kapatmak için {Settings.HotkeyScreen}.", 2.5);
            StartScreenHideTimer();
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Error("Ekranı çevir", e);
            Status("Hata: " + e.Message, 6);
        }
        finally
        {
            if (_screenCts == cts) _screenCts = null;
            StateChanged?.Invoke();
        }
    }

    /// <summary>Ayara göre yalnızca konuşma, görev ve açıklama yazılarını bırakır (menü, HUD, sayılar çevrilmez).</summary>
    private IReadOnlyList<TextGroup> ScreenGroups(IReadOnlyList<TextGroup> groups) =>
        (Settings.ScreenStoryOnly ? StoryFilter.Apply(groups) : groups).Take(ScreenGrouper.MaxGroups).ToList();

    /// <summary>Grupların paragraflarını çevirir, katmanda (ve keyer'da) kendi yerlerine yazar.</summary>
    private async Task TranslateGroupsAsync(IReadOnlyList<TextGroup> groups, string hubMode, CancellationToken ct, string idPrefix = "g")
    {
        var flat = new List<string>();
        var owner = new List<(int Group, int Para)>();
        for (int g = 0; g < groups.Count; g++)
            for (int p = 0; p < groups[g].Paragraphs.Count; p++)
            {
                flat.Add(groups[g].Paragraphs[p]);
                owner.Add((g, p));
            }

        var translated = groups.Select(g => g.Paragraphs.Select(_ => (string?)null).ToArray()).ToArray();
        var changed = new bool[groups.Count];

        void Render(int g)
        {
            var parts = groups[g].Paragraphs.Select((src, i) => translated[g][i] ?? src).ToList();
            bool pending = translated[g].Any(t => t is null);
            var item = new OverlayItem($"{idPrefix}{g}", string.Join("\n", parts), groups[g].Box, groups[g].LineHeight, pending);
            ForEachOverlay(o => o.AddItem(item));
        }

        await Translation.TranslateAsync(flat, u =>
        {
            var (g, p) = owner[u.Index];
            _ui.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested) return;
                translated[g][p] = u.Translation;
                changed[g] = true;
                Render(g);
                LastSource = flat[u.Index];
                LastTranslation = u.Translation;
                TranslationChanged?.Invoke();
            });
        }, ct);

        await _ui.InvokeAsync(() =>
        {
            if (ct.IsCancellationRequested) return;
            var shared = new List<SharedItem>();
            for (int g = 0; g < groups.Count; g++)
            {
                if (!changed[g])
                {
                    ForEachOverlay(o => o.RemoveItem($"{idPrefix}{g}"));
                    continue;
                }
                // Hâlâ bekleyen paragraf kaldıysa (motor hatası) kaynağıyla bekleme işaretsiz göster.
                if (translated[g].Any(t => t is null)) { for (int i = 0; i < translated[g].Length; i++) translated[g][i] ??= groups[g].Paragraphs[i]; Render(g); }
                ForEachOverlay(o => o.UpdateItem($"{idPrefix}{g}", string.Join("\n", translated[g]!)));
                shared.Add(new SharedItem(groups[g].Source, string.Join("\n", translated[g]!), SharedBox.From(groups[g].Box), groups[g].LineHeight));
            }
            Hub.Publish(hubMode, shared);
        });
    }

    private void StartScreenHideTimer()
    {
        _screenHideTimer?.Stop();
        if (Settings.ScreenTranslateSeconds <= 0) return;
        _screenHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Settings.ScreenTranslateSeconds) };
        _screenHideTimer.Tick += (_, _) => ClearScreen();
        _screenHideTimer.Start();
    }

    public void ClearScreen()
    {
        _screenCts?.Cancel();
        _screenCts = null;
        _screenHideTimer?.Stop();
        ForEachOverlay(o =>
        {
            foreach (var id in o.ItemIds.Where(i => i.StartsWith('g') || i.StartsWith('v')).ToList()) o.RemoveItem(id);
            // Örnek gösterimden kalan altyazı bandı da kalksın (canlı altyazı açıksa o kendi bandını yönetir).
            if (!LiveRunning) o.ClearBar();
        });
        Overlay.HideStatus();
        if (ScreenShown) Hub.Clear();
        ScreenShown = false;
        StateChanged?.Invoke();
    }

    // ===================== Gemini görsel mod =====================

    public async Task VisionAsync()
    {
        if (ScreenShown)
        {
            ClearScreen();
            return;
        }
        if (!Allowed()) return;
        if (!Gemini.IsConfigured)
        {
            Status("Görsel çeviri için Gemini anahtarı gerekli (Ayarlar › Çeviri).", 6);
            return;
        }
        var cts = new CancellationTokenSource();
        _screenCts = cts;
        try
        {
            var target = ResolveTarget(out var error);
            if (target is null) { Status(error, 6); return; }
            Overlay.SetTarget(target.Bounds);
            Overlay.ShowStatus("Ekran görüntüsü Gemini'ye gönderiliyor…", 0);
            var frame = await CaptureAsync(target);
            var png = await Task.Run(() => EncodePng(frame.Width > 1600 ? frame.Scale(1600.0 / frame.Width) : frame));
            var items = await Gemini.TranslateImageAsync(png, Translation.ContextFor(Settings), cts.Token);
            if (cts.IsCancellationRequested) return;
            if (items.Count == 0)
            {
                Overlay.ShowStatus("Gemini ekranda çevrilecek yazı bulmadı.", 3);
                return;
            }
            ScreenShown = true;
            var shared = new List<SharedItem>();
            int n = 0;
            foreach (var it in items)
            {
                int lines = Math.Max(1, it.Source.Split('\n').Length);
                double lh = Math.Clamp(it.Box.Height / lines, 0.012, 0.08);
                var item = new OverlayItem($"v{n++}", it.Translation, it.Box, lh);
                ForEachOverlay(o => o.AddItem(item));
                shared.Add(new SharedItem(it.Source, it.Translation, SharedBox.From(it.Box), lh));
                Cache.Put(Settings.ActiveProfileId, it.Source, Settings.TargetLanguage, it.Translation, 1);
            }
            Hub.Publish("ekran", shared);
            LastSource = items[^1].Source;
            LastTranslation = items[^1].Translation;
            TranslationChanged?.Invoke();
            Overlay.ShowStatus($"Gemini görsel çeviri hazır. Kapatmak için {Settings.HotkeyVision}.", 2.5);
            StartScreenHideTimer();
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Error("Görsel çeviri", e);
            Status("Görsel çeviri: " + e.Message, 6);
        }
        finally
        {
            if (_screenCts == cts) _screenCts = null;
            StateChanged?.Invoke();
        }
    }

    private static byte[] EncodePng(Frame frame)
    {
        var bmp = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null, frame.Pixels, frame.Stride);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    // ===================== F10: Canlı bölge takibi =====================

    public void ToggleLive()
    {
        if (LiveRunning) StopLive();
        else StartLive();
    }

    public void StartLive()
    {
        if (LiveRunning || !Allowed()) return;
        var cts = new CancellationTokenSource();
        _liveCts = cts;
        Stats.Reset();
        Overlay.ShowStatus($"Canlı altyazı çevirisi açık ({Settings.HotkeyLive} ile kapatın).", 2.5);
        // Hangi alanın okunduğu görünsün (yanlış yeri okuyorsa kullanıcı hemen fark eder).
        Overlay.SetTarget(OverlayBounds(ResolveTarget(out _) ?? new CaptureTarget("", DefaultTarget().Bounds, IntPtr.Zero)));
        Overlay.FlashRegion(Settings.EffectiveRegion, $"Canlı altyazı bu alanı okuyor  ({Settings.HotkeySelectRegion}: alanı değiştir)", 3);
        ApplySubtitleHotkeys();
        StateChanged?.Invoke();
        _ = Task.Run(() => LiveLoopAsync(cts.Token));
    }

    public void StopLive()
    {
        if (_liveCts is null) return;
        _liveCts.Cancel();
        _liveCts = null;
        Overlay.HideRegion();
        ForEachOverlay(o => o.ClearBar());
        ApplySubtitleHotkeys();
        Hub.Clear();
        Overlay.ShowStatus("Canlı çeviri kapandı.", 1.5);
        StateChanged?.Invoke();
    }

    /// <summary>Altyazının önden çevrilmesi: kararlı sayılmadan (bir kare önce) başlatılan hızlı çeviri.</summary>
    private sealed class Speculation(string key, CancellationTokenSource cts)
    {
        public string Key { get; } = key;
        public CancellationTokenSource Cts { get; } = cts;

        /// <summary>İşi iptal eder. İş bitmişse anahtarı çoktan bırakılmıştır (Dispose): o zaman yapılacak bir şey yok.</summary>
        public void Cancel()
        {
            try { Cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }
        public Task<IReadOnlyList<TranslationUpdate>>? Task;
        public readonly object Lock = new();
        /// <summary>Önden gelen son sonuç (henüz onaylanmadıysa gösterilmemiştir).</summary>
        public TranslationUpdate? Latest;
        /// <summary>Altyazı onaylanınca atanır: bundan sonra gelen sonuçlar doğrudan gösterilir.</summary>
        public Action<TranslationUpdate>? Show;
    }

    /// <summary>
    /// Önden çeviri yalnız hızlı yol yerel ekran kartı modeliyse yapılır: boşa giden (iptal edilen) çeviriler ücretli ya da
    /// kotalı bir hizmeti (Gemini, MyMemory) harcamasın.
    /// </summary>
    private bool CanTranslateAhead()
    {
        var (main, fast, hybrid) = Translation.PickEngines(Settings);
        return (hybrid ? fast?.Kind : main?.Kind) == EngineKind.LocalGpu;
    }

    /// <summary>Canlı altyazının hız ölçümü (ana sayfadaki gecikme satırı okur).</summary>
    public LiveTiming? LiveTimingInfo { get; private set; }

    /// <summary>
    /// Altyazı alanı otomatik aransın mı: ayar açık, kullanıcı bu oyunda alanı elle çizmemiş ve alan henüz bulunmamış
    /// (ya da otomatik bulunan alanda <see cref="RegionLearner.IdleAfter"/> boyunca altyazı görülmemiş).
    /// </summary>
    private bool AutoRegionWanted(TimeSpan sinceSubtitle) => RegionLearner.ShouldSearch(Settings, sinceSubtitle);

    /// <summary>Altyazı alanı otomatik bulunduysa durum yazısı için (Görünüm sayfası okur).</summary>
    public string AutoRegionStatus
    {
        get
        {
            var p = Settings.ActiveProfile;
            if (p.AutoOff) return "Elle çizilen alan kullanılıyor.";
            if (!Settings.AutoDetectSubtitle) return "Otomatik bulma kapalı.";
            if (p.Region is { } r && p.RegionAuto) return $"Bulundu: ekranın {RegionWords(r)}.";
            if (!RegionLearner.ShouldSearch(Settings, TimeSpan.Zero)) return "Önceden seçilen alan kullanılıyor.";
            return LiveRunning ? "Aranıyor… (oyunda bir altyazı çıkınca bulunur)" : "Canlı altyazı açılınca aranır.";
        }
    }

    private static string RegionWords(TextBox r)
    {
        string v = r.CenterY > 0.66 ? "alt" : r.CenterY > 0.33 ? "orta" : "üst";
        string h = r.CenterX < 0.33 ? "solu" : r.CenterX > 0.66 ? "sağı" : "ortası";
        return v == "orta" && h == "ortası" ? "ortası" : $"{v} {h}";
    }

    /// <summary>Elle alan çizildi ya da seçildi: bu oyunda otomatik arama yapılmaz.</summary>
    public void MarkRegionManual()
    {
        Settings.ActiveProfile.AutoOff = true;
        Settings.ActiveProfile.RegionAuto = false;
    }

    /// <summary>Otomatik bulmaya geri dön: elle çizilen alan bırakılır, alan yeniden aranır.</summary>
    public void ResetAutoRegion()
    {
        var p = Settings.ActiveProfile;
        p.AutoOff = false;
        p.RegionAuto = false;
        p.Region = null;
        Settings.Region = new AppSettings().Region;
        SaveSettings();
        StateChanged?.Invoke();
    }

    /// <summary>Ekranın alt yarısını okuyup <see cref="RegionLearner"/>'a verir; alan kilitlenince profile kaydeder.</summary>
    private async Task AutoRegionScanAsync(CaptureTarget target, RegionLearner learner, CancellationToken ct)
    {
        var half = new TextBox(0, RegionLearner.MinTop, 1, 1);
        try
        {
            var frame = await CaptureAsync(target, half);
            var reading = await ReadAsync(frame, ct);
            var groups = ScreenGrouper.Group(reading, int.MaxValue)
                .Select(g => g with { Box = g.Box.Within(half), LineHeight = g.LineHeight * half.Height })
                .ToList();
            if (learner.Feed(groups, DateTime.UtcNow) is not { } found) return;
            var p = Settings.ActiveProfile;
            p.Region = found;
            p.RegionAuto = true;
            SaveSettings();
            Log.Info($"Altyazı alanı otomatik bulundu: {found.Left:0.00},{found.Top:0.00} – {found.Right:0.00},{found.Bottom:0.00}");
            _ = _ui.InvokeAsync(() =>
            {
                Overlay.FlashRegion(found, "Altyazı alanı bulundu", 2.5);
                StateChanged?.Invoke();
            });
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) { Log.Error("Otomatik altyazı alanı", e); }
    }

    /// <summary>Örtü kullanılsın mı: altyazı oyundaki yerinin üstüne yapıştırılıyorsa.</summary>
    // Anında örtü (1.0.15–1.0.16) gerçek oyunda tutarsız çıktı: kapalı. Türkçe kutu 1.0.14'teki gibi çeviri gelince
    // altyazının üstüne yapışır. Kod yerinde duruyor; yeniden denemek için burayı aç.
    private const bool CoverMode = false;

    private async Task LiveLoopAsync(CancellationToken ct)
    {
        var scheduler = new ReadScheduler();
        var stabilizer = new SubtitleStabilizer();
        byte[]? sentSig = null;
        IFrameFeed? liveFeed = null;
        long feedSeen = 0;
        var timing = new LiveTiming();
        LiveTimingInfo = timing;
        var cover = new CoverLifecycle();
        var learner = new RegionLearner();
        DateTime nextAutoScan = DateTime.MinValue, lastSubtitleSeen = DateTime.UtcNow;
        TimeSpan coverExposed = TimeSpan.Zero;
        Speculation? spec = null;
        string captureMode = "";
        long seq = 0, shownSeq = 0;
        DateTime shownAt = DateTime.MinValue;
        string shownText = "";
        bool clearPending = false;
        string lastError = "";
        // Son okumanın sonucu. Görüntü değişmediği için okuma atlanan karelerde de sabitleyiciye bu verilir:
        // böylece noktalamasız bir satır ikinci karede çevrilir, altyazı kalkınca da çeviri ekrandan silinir.
        string lastText = "";
        TextBox? lastBox = null;
        double lastLh = 0.035;

        while (!ct.IsCancellationRequested)
        {
            var started = DateTime.UtcNow;
            if (timing.TakeSummary(started) is { } speed) Log.Info($"Canlı altyazı hızı (son 1 dk): {speed}.");
            try
            {
                var target = ResolveTarget(out var error);
                if (target is null)
                {
                    if (error != lastError) Status(error, 6);
                    lastError = error;
                    await Task.Delay(1500, ct);
                    continue;
                }
                lastError = "";
                _liveHiddenStream = HiddenStream(target);
                await SetOverlayTargetAsync(OverlayBounds(target));
                if (started >= nextAutoScan && AutoRegionWanted(started - lastSubtitleSeen))
                {
                    nextAutoScan = started.AddSeconds(1);
                    await AutoRegionScanAsync(target, learner, ct);
                }
                var region = Settings.EffectiveRegion;
                liveFeed = target.Feed;
                feedSeen = liveFeed?.FrameCount ?? 0;
                var frame = await CaptureAsync(target, region);
                if (LastCaptureMode != captureMode)
                {
                    captureMode = LastCaptureMode;
                    Log.Info($"Canlı altyazı okuma yolu: {captureMode}" + (captureMode == "gizleyerek" ? " (katman okuma anında gizleniyor, titreyebilir)" : ""));
                }
                var frameSig = frame.Signature();
                if (scheduler.ShouldRead(frameSig))
                {
                    var readClock = System.Diagnostics.Stopwatch.StartNew();
                    var reading = await ReadAsync(frame, ct);
                    timing.AddRead(readClock.Elapsed);
                    var lines = reading.Lines
                        .Select(l => l with { Text = OcrCleaner.CleanLine(l.Text) })
                        .Where(l => OcrCleaner.IsWords(l.Text) && !OcrCleaner.IsButtonPrompt(l.Text))
                        .OrderBy(l => l.Box.Top)
                        .ToList();
                    lines = ScreenGrouper.DropStrayLines(lines).ToList();
                    lastText = string.Join("\n", ScreenGrouper.Paragraphs(lines.Select(l => l.Text)));
                    lastBox = null;
                    TextBox? localBox = null;
                    if (lines.Count > 0)
                    {
                        var local = lines.Skip(1).Aggregate(lines[0].Box, (a, l) => a.Union(l.Box));
                        localBox = local;
                        lastBox = local.Within(region);
                        lastLh = lines.Select(l => l.Box.Height).OrderBy(h => h).ElementAt(lines.Count / 2) * region.Height;
                        lastSubtitleSeen = started;
                    }
                    if (CoverMode)
                    {
                        // Örtü: yeni yazı görüldüğü karede oyunun altyazı çerçevesi bulunup hemen kapatılır; Türkçe sonra dolar.
                        if (localBox is { } lb && cover.Seen(lastText, started) is var step && step != CoverStep.None)
                        {
                            var found = PanelFinder.Find(frame.Pixels, frame.Width, frame.Height, lb, new TextBox(0, 0, 1, 1));
                            var panel = found.Panel.Within(region);
                            var bg = System.Windows.Media.Color.FromRgb((byte)(found.Background >> 16), (byte)(found.Background >> 8), (byte)found.Background);
                            bool fresh = step == CoverStep.Show;
                            await _ui.InvokeAsync(() => ForEachOverlay(o => { if (o != Overlay || !_liveHiddenStream) o.ShowCover(panel, bg, fresh); }));
                            if (fresh)
                            {
                                // İngilizcenin açık kaldığı süre: kare yakalanana dek ortalama yarım dönem + okuma + çizim.
                                var halfPeriod = TimeSpan.FromMilliseconds(500.0 / Math.Clamp(Settings.LiveFps, 1, 15));
                                coverExposed = DateTime.UtcNow - started + halfPeriod;
                            }
                        }
                        else if (localBox is null && cover.Gone(started))
                        {
                            // Türkçe gelmeden altyazı kalktı: boş örtü ekranda kalmasın.
                            await _ui.InvokeAsync(() => ForEachOverlay(o => o.ClearCover()));
                        }
                    }
                }

                {
                    var textBox = lastBox;
                    double lh = lastLh;
                    // Satırın kalkması saate bağlı; okuma boş ama bölge gönderilen altyazıdan beri değişmediyse
                    // OCR yazıyı kaçırmış sayılır ve satır bir süre daha tutulur.
                    bool regionUnchanged = sentSig is not null && !FrameSignature.Changed(sentSig, frameSig, 12);
                    var action = stabilizer.Feed(lastText, DateTime.UtcNow, regionUnchanged);
                    if (action.Kind == StabilizerKind.Translate) sentSig = frameSig;
                    else if (action.Kind == StabilizerKind.Clear) sentSig = null;
                    if (action.Kind == StabilizerKind.Translate)
                    {
                        long mySeq = ++seq;
                        var source = action.Text;
                        var box = textBox;
                        double myLh = lh;
                        clearPending = false;
                        var translateClock = System.Diagnostics.Stopwatch.StartNew();
                        int timed = 0;
                        int reported = 0;
                        void Show(TranslationUpdate u)
                        {
                            if (Interlocked.Exchange(ref timed, 1) == 0)
                                timing.AddTranslation(translateClock.Elapsed, u.Origin is TranslationOrigin.Cache or TranslationOrigin.Pack, u.Origin == TranslationOrigin.Pack);
                            ShowOnUi(u);
                        }
                        void ShowOnUi(TranslationUpdate u) => _ui.InvokeAsync(() =>
                        {
                            if (ct.IsCancellationRequested || mySeq < shownSeq) return;
                            shownSeq = mySeq;
                            shownAt = DateTime.UtcNow;
                            shownText = u.Translation;
                            var tag = u.Origin == TranslationOrigin.Pack ? CurrentPackTag() : null;
                            if (Interlocked.Exchange(ref reported, 1) == 0) ReportToPool(source, u.Origin);
                            if (CoverMode)
                            {
                                ForEachOverlay(o => { if (o != Overlay || !_liveHiddenStream) o.FillCover(u.Translation, source, box, myLh, tag); });
                                if (cover.Translated(DateTime.UtcNow) is { } sinceSeen)
                                    timing.AddLatency(coverExposed, sinceSeen + coverExposed);
                            }
                            else ForEachOverlay(o => o.ShowSubtitle(u.Translation, source, o == Overlay && _liveHiddenStream ? null : box, myLh, tag));
                            Hub.Publish("altyazi", new[] { new SharedItem(source, u.Translation, box is { } b ? SharedBox.From(b) : null, myLh, tag?.Title, tag?.Id) });
                            LastSource = source;
                            LastTranslation = u.Translation;
                            TranslationChanged?.Invoke();
                        });
                        // Önceki karede önden çevrilmeye başlanan altyazı buysa o iş kullanılır (çeviri belki çoktan hazır).
                        var reuse = spec is not null && spec.Key == TextMatch.Normalize(source) ? spec : null;
                        if (reuse is null) spec?.Cancel();
                        spec = null;
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                IReadOnlyList<TranslationUpdate> results;
                                if (reuse is not null)
                                {
                                    lock (reuse.Lock)
                                    {
                                        reuse.Show = Show;
                                        if (reuse.Latest is { } ready) Show(ready);
                                    }
                                    results = await reuse.Task!;
                                    // Önden çeviri yalnız hızlı yoldu: melez modda kaliteli motor ardından iyileştirir.
                                    if (Translation.PickEngines(Settings).Hybrid)
                                    {
                                        var better = await Translation.TranslateAsync(new[] { source }, Show, TranslateMode.QualityOnly, ct);
                                        if (better.Count > 0 && better[0].Origin != TranslationOrigin.Unchanged) results = better;
                                    }
                                }
                                else
                                {
                                    results = await Translation.TranslateAsync(new[] { source }, Show, ct);
                                }
                                RecordStats(results, translateClock.Elapsed);
                                if (results.Count == 0 || results[0].Origin == TranslationOrigin.Unchanged && results[0].Translation == source)
                                {
                                    // Çevrilemedi (motor hatası) ya da zaten Türkçe: ekranda kaldıkça yeniden denensin.
                                    if (!string.IsNullOrEmpty(Translation.LastError)) stabilizer.ForgetSent();
                                }
                            }
                            catch (OperationCanceledException) { }
                            catch (Exception e)
                            {
                                Log.Error("Canlı çeviri", e);
                                stabilizer.ForgetSent();
                            }
                        }, ct);
                    }
                    else if (action.Kind == StabilizerKind.Clear)
                    {
                        clearPending = true;
                        spec?.Cancel();
                        spec = null;
                    }
                    else if (stabilizer.Pending is { } pending && CanTranslateAhead())
                    {
                        // Yeni altyazı göründü ama kararlı sayılması için bir kare daha gerekiyor: o kareyi beklemeden
                        // çeviriye başla. Onaylanınca sonuç hemen gösterilir; altyazı değişirse iş iptal edilir.
                        var key = TextMatch.Normalize(pending);
                        if (spec?.Key != key)
                        {
                            spec?.Cancel();
                            var sp = new Speculation(key, CancellationTokenSource.CreateLinkedTokenSource(ct));
                            sp.Task = Task.Run(() => Translation.TranslateAsync(new[] { pending }, u =>
                            {
                                lock (sp.Lock)
                                {
                                    sp.Latest = u;
                                    sp.Show?.Invoke(u);
                                }
                            }, TranslateMode.FastOnly, sp.Cts.Token));
                            _ = sp.Task.ContinueWith(t => { _ = t.Exception; sp.Cts.Dispose(); }, TaskScheduler.Default);
                            spec = sp;
                        }
                    }
                }

                if (clearPending && shownText.Length > 0)
                {
                    var minShow = TimeSpan.FromMilliseconds(Math.Clamp(1200 + shownText.Length * 45, 1500, 6000));
                    if (CoverMode && lastBox is not null && DateTime.UtcNow - shownAt >= minShow)
                    {
                        // Eski Türkçenin süresi doldu ama yeni altyazı çoktan örtüldü: örtü yerinde kalsın.
                        clearPending = false;
                        shownText = "";
                    }
                    else if (CoverMode && CoverLifecycle.SeenRecently(started, lastSubtitleSeen))
                    {
                        // Yazı az önce okundu; birkaç karelik okuma kaçağı yüzünden Türkçe silinip İngilizce açılmasın.
                    }
                    else if (DateTime.UtcNow - shownAt >= minShow)
                    {
                        clearPending = false;
                        shownText = "";
                        cover.Reset();
                        await _ui.InvokeAsync(() =>
                        {
                            ForEachOverlay(o => o.ClearBar());
                            Hub.Publish("altyazi", Array.Empty<SharedItem>());
                        });
                    }
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e)
            {
                Log.Error("Canlı döngü", e);
                if (e.Message != lastError) Status("Canlı çeviri: " + e.Message, 6);
                lastError = e.Message;
                try { await Task.Delay(1000, ct); } catch (OperationCanceledException) { break; }
            }

            var period = TimeSpan.FromMilliseconds(1000.0 / Math.Clamp(Settings.LiveFps, 1, 15));
            var elapsed = DateTime.UtcNow - started;
            // Yeni beliren altyazı ikinci kareyle onaylanmayı bekliyor: o kare hemen okunur (Türkçe bir dönem erken gelir).
            // Okuma uzun sürüyorsa (işlemci yüklü) acele edilmez.
            if (stabilizer.Unsettled && elapsed < period * 2) period = MinLivePeriod;
            var wait = period - elapsed;
            if (wait < MinLivePeriod - elapsed) wait = MinLivePeriod - elapsed;
            try
            {
                if (liveFeed is { } lf)
                {
                    // PS5 karesi kendisi geliyor: sabit süre beklemek yerine yeni kare gelince okunur (en geç bir dönem).
                    if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
                    await lf.WaitNextAsync(feedSeen, period, ct);
                    feedSeen = lf.FrameCount;
                }
                else if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Canlı döngünün iki okuması arasındaki en kısa süre (işlemciyi boşuna yakmamak için).</summary>
    private static readonly TimeSpan MinLivePeriod = TimeSpan.FromMilliseconds(40);

    // ===================== Ctrl+F10: Canlı tam ekran =====================

    public void ToggleLiveScreen()
    {
        if (LiveScreenRunning) StopLiveScreen();
        else StartLiveScreen();
    }

    public void StartLiveScreen()
    {
        if (LiveScreenRunning || !Allowed()) return;
        ClearScreen();
        var cts = new CancellationTokenSource();
        _liveScreenCts = cts;
        Stats.Reset();
        Log.Info($"Sürekli tam ekran çevirisi açıldı (katman yayında görünür: {!Overlay.ExcludedFromCapture}).");
        var off = Settings.ScreenContinuous ? Settings.HotkeyScreen : Settings.HotkeyLiveScreen;
        Overlay.ShowStatus($"Tüm ekran sürekli çevriliyor: menü ya da diyalog değiştikçe yeni yazılar da çevrilir. Kapatmak için {off}.", 4);
        StateChanged?.Invoke();
        _ = Task.Run(() => LiveScreenLoopAsync(cts.Token));
    }

    public void StopLiveScreen()
    {
        if (_liveScreenCts is null) return;
        _liveScreenCts.Cancel();
        _liveScreenCts = null;
        Log.Info("Sürekli tam ekran çevirisi kapandı.");
        ForEachOverlay(o =>
        {
            foreach (var id in o.ItemIds.Where(i => i.StartsWith('s')).ToList()) o.RemoveItem(id);
        });
        Hub.Clear();
        StateChanged?.Invoke();
    }

    /// <summary>Tanılama: canlı tam ekran döngüsünün adımları (testler dinler).</summary>
    public event Action<string>? LiveTrace;
    private bool _liveDrawLogged;

    /// <summary>
    /// Sürekli tam ekranda bir yazı grubu. Kimliği ekranda kaldıkça aynıdır; kutusu her okumada güncellenir.
    /// Alanlar yalnızca arayüz iş parçacığında değiştirilir (Alive hariç); döngü <c>shown</c> listesini kilitle değiştirir.
    /// </summary>
    private sealed class LiveGroup
    {
        public required string Id;
        public required string Key;
        public required string Source;
        public required IReadOnlyList<string> Paragraphs;
        public required string?[] Parts;
        public TextBox Box;
        public double LineHeight;
        public string? Translation;
        public int Missing;
        public bool Requested;
        /// <summary>Kaliteli motorla iyileştirme istendi (ekran bir süre aynı kalınca).</summary>
        public bool QualityRequested;
        public DateTime FirstSeen;
        /// <summary>Çeviri başarısız olduysa bu zamandan sonra yeniden denenir (motoru boğmadan).</summary>
        public DateTime RetryAt;
        public volatile bool Alive = true;
    }

    private async Task LiveScreenLoopAsync(CancellationToken ct)
    {
        // Görüntü değişmese de en geç birkaç turda bir yeniden okunur (küçük yazı değişimleri özette görünmeyebilir).
        var scheduler = new ReadScheduler(threshold: 8, maxReuse: 3);
        var shown = new List<LiveGroup>();
        int counter = 0;
        string lastError = "";
        // Hızlı iş: yeni çıkan yazılar (yama, önbellek, hızlı motor) — ekran hiç beklemez.
        // İyileştirme işi: ekranda birkaç saniyedir duran yazılar kaliteli motorla (melez mod). Hızlı işi bekletmez.
        Task? fastJob = null, qualityJob = null;
        int readCount = 0;
        _liveDrawLogged = false;

        while (!ct.IsCancellationRequested)
        {
            var started = DateTime.UtcNow;
            try
            {
                var target = ResolveTarget(out var error);
                if (target is null)
                {
                    if (error != lastError) Status(error, 6);
                    lastError = error;
                    await Task.Delay(1500, ct);
                    continue;
                }
                await SetOverlayTargetAsync(target.Bounds);
                var frame = await CaptureAsync(target);
                if (scheduler.ShouldRead(frame.Signature()))
                {
                    var readStart = DateTime.UtcNow;
                    var groups = ScreenGroups(ScreenGrouper.Group(await ReadAsync(frame, ct), int.MaxValue));
                    if (readCount++ < 2)
                        Log.Info($"Sürekli tam ekran: {target.Name} {frame.Width}x{frame.Height} okundu ({LastCaptureMode}), {groups.Count} yazı grubu.");
                    LiveTrace?.Invoke($"okuma {(DateTime.UtcNow - readStart).TotalMilliseconds:0} ms, {groups.Count} grup, ekranda {shown.Count}, hızlı iş: {fastJob is { IsCompleted: false }}, iyileştirme: {qualityJob is { IsCompleted: false }}");
                    var seen = new HashSet<LiveGroup>();
                    var moved = new List<(LiveGroup G, TextBox Box, double Lh)>();
                    var removed = new List<LiveGroup>();
                    lock (shown)
                    {
                        foreach (var g in groups)
                        {
                            var key = TextMatch.Normalize(g.Source);
                            var match = shown.FirstOrDefault(x => !seen.Contains(x) && (x.Key == key || TextMatch.IsSimilar(x.Key, key, 0.85)));
                            if (match is null)
                            {
                                match = new LiveGroup
                                {
                                    Id = $"s{counter++}", Key = key, Source = g.Source, Paragraphs = g.Paragraphs.ToList(),
                                    Parts = new string?[g.Paragraphs.Count], Box = g.Box, LineHeight = g.LineHeight, FirstSeen = DateTime.UtcNow,
                                };
                                shown.Add(match);
                            }
                            else
                            {
                                match.Missing = 0;
                                moved.Add((match, g.Box, g.LineHeight));
                            }
                            seen.Add(match);
                        }
                        foreach (var gone in shown.Where(x => !seen.Contains(x)).ToList())
                        {
                            if (++gone.Missing < 2) continue;
                            gone.Alive = false;
                            shown.Remove(gone);
                            removed.Add(gone);
                        }
                    }

                    await _ui.InvokeAsync(() =>
                    {
                        foreach (var (g, box, lh) in moved)
                        {
                            g.Box = box;
                            g.LineHeight = lh;
                            if (g.Translation is not null) ForEachOverlay(o => o.AddItem(new OverlayItem(g.Id, g.Translation, box, lh)));
                        }
                        foreach (var g in removed) ForEachOverlay(o => o.RemoveItem(g.Id));
                    });

                    var now = DateTime.UtcNow;
                    List<LiveGroup> snapshot;
                    lock (shown) snapshot = shown.ToList();

                    if (fastJob is null || fastJob.IsCompleted)
                    {
                        var toTranslate = snapshot.Where(x => !x.Requested && now >= x.RetryAt).ToList();
                        if (toTranslate.Count > 0)
                        {
                            foreach (var x in toTranslate) x.Requested = true;
                            fastJob = TranslateLiveGroupsAsync(toTranslate, shown, TranslateMode.FastOnly, ct);
                        }
                    }

                    bool hybrid = Translation.PickEngines(Settings).Hybrid;
                    if (hybrid && (fastJob is null || fastJob.IsCompleted) && (qualityJob is null || qualityJob.IsCompleted))
                    {
                        // Ekran ~3 sn aynı kaldıysa (menüde duruldu, diyalog okunuyor) kaliteli çeviri ile iyileştir.
                        var toImprove = snapshot.Where(x => x.Translation is not null && !x.QualityRequested
                                                            && now - x.FirstSeen >= TimeSpan.FromSeconds(3)).Take(30).ToList();
                        if (toImprove.Count > 0)
                        {
                            foreach (var x in toImprove) x.QualityRequested = true;
                            qualityJob = TranslateLiveGroupsAsync(toImprove, shown, TranslateMode.QualityOnly, ct);
                        }
                    }
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e)
            {
                Log.Error("Canlı tam ekran", e);
                if (e.Message != lastError) Status("Canlı tam ekran: " + e.Message, 6);
                lastError = e.Message;
                try { await Task.Delay(1000, ct); } catch (OperationCanceledException) { break; }
            }

            var wait = TimeSpan.FromMilliseconds(Math.Clamp(Settings.LiveScreenIntervalMs, 300, 10000)) - (DateTime.UtcNow - started);
            if (wait > TimeSpan.Zero)
            {
                try { await Task.Delay(wait, ct); } catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task TranslateLiveGroupsAsync(List<LiveGroup> groups, List<LiveGroup> shown, TranslateMode mode, CancellationToken ct)
    {
        // Ekranın üstünden aşağı: ilk çeviriler göz önündeki yazılara gelsin.
        groups = groups.OrderBy(g => g.Box.Top).ThenBy(g => g.Box.Left).ToList();
        var flat = new List<string>();
        var owner = new List<(LiveGroup G, int P)>();
        foreach (var g in groups)
            for (int p = 0; p < g.Paragraphs.Count; p++)
            {
                flat.Add(g.Paragraphs[p]);
                owner.Add((g, p));
            }
        bool failed = false;
        var started = DateTime.UtcNow;
        int updates = 0;
        LiveTrace?.Invoke($"{(mode == TranslateMode.QualityOnly ? "iyileştirme" : "çeviri")} isteği: {groups.Count} grup, {flat.Count} paragraf");
        try
        {
            var done = await Task.Run(() => Translation.TranslateAsync(flat, u =>
            {
                var (g, p) = owner[u.Index];
                if (Interlocked.Increment(ref updates) == 1)
                    LiveTrace?.Invoke($"ilk sonuç {(DateTime.UtcNow - started).TotalMilliseconds:0} ms sonra ({u.Origin})");
                _ui.InvokeAsync(() =>
                {
                    if (ct.IsCancellationRequested || !g.Alive) return;
                    g.Parts[p] = u.Translation;
                    g.Translation = string.Join("\n", g.Paragraphs.Select((src, i) => g.Parts[i] ?? src));
                    ForEachOverlay(o => o.AddItem(new OverlayItem(g.Id, g.Translation, g.Box, g.LineHeight)));
                    if (!_liveDrawLogged)
                    {
                        _liveDrawLogged = true;
                        Log.Info($"Sürekli tam ekran: ekrana ilk çeviri yazıldı ({(DateTime.UtcNow - started).TotalMilliseconds:0} ms): {g.Translation}");
                    }
                    List<LiveGroup> snapshot;
                    lock (shown) snapshot = shown.ToList();
                    Hub.Publish("ekran", snapshot.Where(x => x.Translation is not null)
                        .Select(x => new SharedItem(x.Source, x.Translation!, SharedBox.From(x.Box), x.LineHeight)).ToList());
                    LastSource = flat[u.Index];
                    LastTranslation = u.Translation;
                    TranslationChanged?.Invoke();
                });
            }, mode, ct), ct);
            if (mode != TranslateMode.QualityOnly) RecordStats(done, DateTime.UtcNow - started);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e)
        {
            Log.Error("Canlı tam ekran çevirisi", e);
            failed = true;
        }
        LiveTrace?.Invoke($"{(mode == TranslateMode.QualityOnly ? "iyileştirme" : "çeviri")} bitti: {(DateTime.UtcNow - started).TotalMilliseconds:0} ms, {updates} sonuç, hata: {Translation.LastError}");
        // İyileştirme başarısızsa hızlı çeviri ekranda kalır; kaliteli motor boğulmasın diye tekrar sorulmaz.
        if (mode == TranslateMode.QualityOnly) return;
        // Motor hata verdiyse çevrilemeyen yazılar ekranda kaldıkça birkaç saniye sonra yeniden denenir.
        // Hata yoksa çevrilmeyenler zaten çevrilecek bir şey değildir (sayı, simge, Türkçe yazı): tekrar sorulmaz.
        if (!failed && string.IsNullOrEmpty(Translation.LastError)) return;
        await _ui.InvokeAsync(() =>
        {
            foreach (var g in groups.Where(g => g.Translation is null))
            {
                g.Requested = false;
                g.RetryAt = DateTime.UtcNow.AddSeconds(4);
            }
        });
    }

    // ===================== Diğer =====================

    public async Task SelectRegionAsync()
    {
        var target = ResolveTarget(out var error);
        if (target is null)
        {
            Status(error, 6);
            return;
        }
        Frame? background = null;
        try { background = await CaptureAsync(target); }
        catch (Exception e) { Log.Error("Bölge seçimi görüntüsü", e); }

        // Katman Parsec/OBS'de görünürken seçici de görünsün; yoksa uzaktan bakan kişi seçiciyi hiç göremez.
        var win = new RegionSelectWindow(target.Bounds, background, Settings.EffectiveRegion, hideFromCapture: Overlay.ExcludedFromCapture);
        if (win.ShowDialog() == true && win.Result is { } region)
        {
            MarkRegionManual();
            if (Settings.ActiveProfile.Region is not null || Settings.ActiveProfile.Id != "genel")
                Settings.ActiveProfile.Region = region;
            else
                Settings.Region = region;
            SaveSettings();
            StateChanged?.Invoke();
            Log.Info($"Okuma alanı kaydedildi: {region.Left:0.00},{region.Top:0.00} – {region.Right:0.00},{region.Bottom:0.00}");
            // Bölge altyazı için çizilir: canlı altyazı kapalıysa hemen başlasın, kullanıcı ayrıca F10'a basmak zorunda kalmasın.
            if (!LiveRunning)
            {
                StartLive();
                Overlay.ShowStatus($"Alan kaydedildi, canlı altyazı çevirisi başladı ({Settings.HotkeyLive} ile kapatın).", 4);
            }
            else
            {
                Overlay.ShowStatus("Alan kaydedildi; canlı altyazı yeni alanı okuyor.", 3);
            }
            Overlay.FlashRegion(region, "✔ Okuma alanı kaydedildi — altyazılar buradan okunacak", 4);
        }
    }

    /// <summary>Tüm çeviri modlarını kapatır (deneme süresi bitince).</summary>
    public void StopAll()
    {
        StopLive();
        StopLiveScreen();
        _screenCts?.Cancel();
        ClearScreen();
    }

    public void ToggleOverlayVisible()
    {
        OverlayHidden = !OverlayHidden;
        Overlay.Visibility = OverlayHidden ? Visibility.Hidden : Visibility.Visible;
        StateChanged?.Invoke();
    }

    /// <summary>Altyazı boyutu/konumu kısayolla değişti (ayarlar ekranı kaydırıcıları yenilesin).</summary>
    public event Action? SubtitleAdjusted;

    /// <summary>
    /// Oyundan çıkmadan altyazıyı büyüt/küçült (scaleStep) ya da yukarı/aşağı taşı (offsetStep, ekran yüzdesi).
    /// Ekranda altyazı varsa hemen yeni haliyle çizilir, yoksa birkaç saniye örnek gösterilir.
    /// </summary>
    public void AdjustSubtitle(double scaleStep, double offsetStep)
    {
        var st = Settings.Subtitle;
        st.Scale = Math.Round(Math.Clamp(st.Scale + scaleStep, SubtitleStyle.MinScale, SubtitleStyle.MaxScale), 2);
        st.OffsetPercent = Math.Round(Math.Clamp(st.OffsetPercent + offsetStep, -40, 80), 1);
        try { SettingsStore.Save(Settings); }
        catch (Exception e) { Log.Error("Ayarlar kaydedilemedi", e); }
        PreviewSubtitleLook();
        Overlay.ShowStatus($"Altyazı boyutu ×{st.Scale:0.0}   •   konum {(st.OffsetPercent > 0 ? "+" : "")}{st.OffsetPercent:0}%", 1.6);
        SubtitleAdjusted?.Invoke();
    }

    /// <summary>Altyazı görünüm ayarı değişti: ekrandaki altyazıyı yeniden çiz, yoksa kısa bir örnek göster.</summary>
    public void PreviewSubtitleLook(bool sampleIfEmpty = true)
    {
        var region = Settings.EffectiveRegion;
        var box = Settings.Placement == SubtitlePlacement.BottomBar ? (TextBox?)null : region;
        ForEachOverlay(o =>
        {
            if (sampleIfEmpty)
                o.PreviewSubtitle("KARAKTER: Altyazı bu boyutta ve bu yerde görünecek.", "KARAKTER: The subtitle will look like this.", box, 0.035);
            else
                o.RefreshSubtitle();
        });
    }

    /// <summary>Görünümü denemek için örnek yazılar.</summary>
    public void ShowSample()
    {
        Overlay.SetTarget(DefaultTarget().Bounds);
        ClearScreen();
        ForEachOverlay(o =>
        {
            o.AddItem(new OverlayItem("g-ornek1", "Görev: Kasabanın batısındaki eski değirmene git", new TextBox(0.03, 0.12, 0.33, 0.16), 0.028));
            o.AddItem(new OverlayItem("g-ornek2", "Envanter\nHaritalar\nAyarlar", new TextBox(0.78, 0.3, 0.92, 0.42), 0.03));
            o.ShowSubtitle("KARAKTER: Acele et, şerif adamları her an burada olabilir!", "KARAKTER: Hurry up, the sheriff's men could be here any minute!",
                Settings.Placement == SubtitlePlacement.BottomBar ? null : Settings.EffectiveRegion, 0.035);
        });
        SubtitleWin?.ShowSample("KARAKTER: Acele et, şerif adamları her an burada olabilir!", "KARAKTER: Hurry up, the sheriff's men could be here any minute!", TimeSpan.FromSeconds(6));
        ScreenShown = true;
        StateChanged?.Invoke();
        _screenHideTimer?.Stop();
        _screenHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _screenHideTimer.Tick += (_, _) => { ClearScreen(); ForEachOverlay(o => o.ClearBar()); };
        _screenHideTimer.Start();
    }

    // ===================== Keyer çıkışı =====================

    public string StartKeyer(int monitorIndex, string color)
    {
        StopKeyer();
        var monitors = ScreenCapture.Monitors();
        if (monitorIndex < 0 || monitorIndex >= monitors.Count) return "Monitör bulunamadı.";
        Keyer = new OverlayWindow(() => Settings, keyer: true, keyColor: color);
        Keyer.Show();
        Keyer.SetTarget(monitors[monitorIndex].Bounds);
        StateChanged?.Invoke();
        return $"Keyer çıkışı açık: {monitors[monitorIndex].Name}";
    }

    public void StopKeyer()
    {
        Keyer?.Close();
        Keyer = null;
        StateChanged?.Invoke();
    }

    private void ForEachOverlay(Action<OverlayWindow> action)
    {
        if (!_ui.CheckAccess())
        {
            _ui.InvokeAsync(() => ForEachOverlay(action));
            return;
        }
        action(Overlay);
        if (Keyer is not null) action(Keyer);
    }

    public void Status(string message, double overlaySeconds = 0)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        Log.Info(message);
        _ui.InvokeAsync(() =>
        {
            StatusChanged?.Invoke(message);
            if (overlaySeconds > 0) Overlay?.ShowStatus(message, overlaySeconds);
        });
    }

    public void Dispose()
    {
        _liveCts?.Cancel();
        _liveScreenCts?.Cancel();
        _phoneCts?.Cancel();
        WindowStream.Reset();
        _screenCts?.Cancel();
        _streamTimer?.Stop();
        Games?.Dispose();
        Hotkeys?.Dispose();
        Server.Dispose();
        Cache.Dispose();
        Paddle.Dispose();
        Keyer?.Close();
        Counter?.Dispose();
        try { _pool?.FlushAsync().Wait(TimeSpan.FromSeconds(2)); } catch { }
        RemotePlay?.Dispose();
        SubtitleWin?.Close();
        Overlay?.Close();
    }
}
