using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using OyunCevirmen.Core.Text;
using OyunCevirmen.Core.Translation;

namespace OyunCevirmen.Core.Settings;

/// <summary>Çeviri motorları. <c>Ollama</c> artık yok; yalnız eski ayar dosyalarını okuyabilmek için duruyor (yüklenirken yerel modele çevrilir).</summary>
public enum EngineKind { Gemini, Ollama, OpenAiCompatible, GoogleFree, MyMemory, LocalGpu }

public enum CaptureSourceKind { Screen, Window }

/// <summary>Katmanın ekran yakalayan programlarda (uzaktan oynama, yayın) görünürlüğü.</summary>
public enum StreamOverlayMode { Auto, Always, Never }

public enum OcrEngineKind { Windows, Paddle }

public enum SubtitlePlacement { CoverRegion, BottomBar, AboveRegion }

public sealed class GlossaryEntry
{
    public string Source { get; set; } = "";
    public string Target { get; set; } = "";
}

/// <summary>Oyuna özel ayarlar: bağlam (çevirmene oyunu anlatır), terim sözlüğü, yama dosyası, okuma bölgesi.</summary>
public sealed class GameProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Genel";
    public string Context { get; set; } = "";
    public List<GlossaryEntry> Glossary { get; set; } = new();
    public string? PackPath { get; set; }
    /// <summary>Kullanıcının "Yeni oyun ekle" ile yazdığı oyun adı: tanınmayan oyunun satırları bu adla havuza gider.</summary>
    public string? ManualGame { get; set; }
    /// <summary>Elle yazılan oyunun girildiği an (PS5 profilinde süresi dolar; konsolda oyun değişebilir).</summary>
    public DateTime? ManualGameSince { get; set; }
    public TextBox? Region { get; set; }
    /// <summary>Alan otomatik bulundu (elle çizilmedi): uzun süre altyazı görülmezse yeniden aranır.</summary>
    public bool RegionAuto { get; set; }
    /// <summary>Kullanıcı alanı elle çizdi: bu oyunda otomatik arama yapılmaz.</summary>
    public bool AutoOff { get; set; }
    /// <summary>Bu profil açıkken kullanılacak pencere (boşsa genel ayar geçerli).</summary>
    public string? WindowTitle { get; set; }
    /// <summary>Oyunun program adları (".exe" olmadan): oyun öne gelince bu profil kendiliğinden açılır.</summary>
    public List<string> Processes { get; set; } = new();

    /// <summary>Arayüzde düzenlemek için: virgülle ayrılmış program adları.</summary>
    [JsonIgnore]
    public string ProcessesText
    {
        get => string.Join(", ", Processes);
        set => Processes = (value ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? p[..^4] : p)
            .Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}

/// <summary>
/// Ayrı altyazı penceresi: çeviriler oyunun üstüne değil, istenen monitöre (ör. kasa içi Lian Li ekranı, ikinci monitör)
/// sürükleyip bırakılan ayrı bir pencerede gösterilir. Konum ve boyut fiziksel piksel, sanal masaüstü koordinatı.
/// </summary>
/// <summary>
/// Oyun içi telefon çevirisi: oyundaki telefon ekranının alanı ayrı okunur, çevirileri ayrı, taşınabilir pencerede
/// mesaj mesaj listelenir (altyazı çevirisinden bağımsız).
/// </summary>
public sealed class PhoneSettings
{
    /// <summary>Okunan görüntüye göre telefon alanı (0-1 arası oranlar). Boşsa telefon çevirisi başlatılamaz.</summary>
    public TextBox? Region { get; set; }
    /// <summary>Pencerenin yeri ve boyutu (WPF birimi). Boşsa ekranın sağına yerleşir.</summary>
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double Width { get; set; } = 380;
    public double Height { get; set; } = 560;
    /// <summary>Türkçenin altında İngilizce aslı da küçük yazılsın.</summary>
    public bool ShowEnglish { get; set; } = true;
}

public sealed class SubtitleWindowSettings
{
    public bool Enabled { get; set; }
    /// <summary>Altyazı ayrı pencerede gösterilirken oyunun üstüne de çizilsin mi.</summary>
    public bool AlsoOnGame { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    /// <summary>0 ise henüz yerleştirilmemiş: ilk açılışta uygun bir monitöre konur.</summary>
    public int Width { get; set; }
    public int Height { get; set; }
    public double FontSize { get; set; } = 56;
    public int BackgroundOpacity { get; set; } = 85;
    public bool ShowSource { get; set; }
    public bool ShowPrevious { get; set; }

    public const double MinFont = 16, MaxFont = 140;
}

/// <summary>PS5 görüntüsünü bilgisayara getiren program.</summary>
public enum Ps5Client
{
    /// <summary>Uygulamanın içinde, gizli chiaki-ng motoruyla (eşleştirme Oyun Çevirmen'de yapılır).</summary>
    BuiltIn,
    /// <summary>Sony'nin resmî PS Remote Play uygulaması (giriş ve bağlantı o uygulamada yapılır; penceresi okunur).</summary>
    SonyApp,
}

/// <summary>Uygulama içinden eşleştirilmiş PS5 (Remote Play) bilgileri. Anahtarlar DPAPI ile şifreli saklanır.</summary>
public sealed class RemotePlaySettings
{
    /// <summary>PS5 görüntüsü hangi programla gelir (kurulum sihirbazında seçilir).</summary>
    public Ps5Client Client { get; set; } = Ps5Client.BuiltIn;
    public string Host { get; set; } = "";
    public string Nickname { get; set; } = "";
    public string Mac { get; set; } = "";
    /// <summary>Giriş yapılan PSN hesabının adı (yalnız gösterim için).</summary>
    public string OnlineId { get; set; } = "";
    /// <summary>PSN hesap kimliği (8 bayt, base64). Gizli değildir ama yine de şifreli tutulur.</summary>
    public string AccountIdProtected { get; set; } = "";
    public string RegistKeyProtected { get; set; } = "";
    /// <summary>"PS5'te açık oyunu tanı" için Sony yenileme anahtarı (DPAPI ile şifreli); boşsa kapalı.</summary>
    public string PresenceTokenProtected { get; set; } = "";
    /// <summary>Anahtarın alındığı giriş istemcisinin sürümü (PsnAuth.ClientVersion); eskiyse yeniden giriş gerekir.</summary>
    public int PresenceClientVersion { get; set; }
    /// <summary>"Otomatik oyun tanıma için yeniden giriş yapın" uyarısı bu kullanıcıya gösterildi.</summary>
    public bool PresenceReloginNoticeShown { get; set; }
    /// <summary>
    /// Uyarı uygulamanın içinde (pencere olarak) gösterildi. 1.0.20 uyarıyı yalnız Windows bildirimiyle verip
    /// <see cref="PresenceReloginNoticeShown"/>'u işaretliyordu; bildirimi kaçıranlar pencereyi bu ayrı kayıtla görür.
    /// </summary>
    public bool PresenceReloginPopupShown { get; set; }
    /// <summary>Çevrimiçi durumu okunan, giriş yapılan hesabın numarası ve adı.</summary>
    public string PresenceAccountId { get; set; } = "";
    public string PresenceOnlineId { get; set; } = "";
    /// <summary>Oyunu en son tanınan hesap (arkadaş listesinde birden fazla oynayan varsa önce bu seçilir).</summary>
    public string PresencePlayerId { get; set; } = "";
    public string MorningProtected { get; set; } = "";
    /// <summary>Görüntü aktarılırken yayın penceresi uygulamanın içinde gösterilsin (gizli pencere).</summary>
    public bool Embedded { get; set; } = true;
    /// <summary>Konsol uykudaysa görüntü aktarılırken uyandırılsın.</summary>
    public bool WakeConsole { get; set; } = true;
    public string Resolution { get; set; } = "1080p";

    public bool IsPaired => Host.Length > 0 && RegistKeyProtected.Length > 0 && MorningProtected.Length > 0;
    /// <summary>Türkçe dublaj (capiche.gg): PS5 görüntüsü tarayıcının seçebilmesi için normal pencerede açılır.</summary>
    public bool Dubbing { get; set; }
    /// <summary>PS5 sesi bilgisayardan da gelsin (chiaki-ng ses düzeyi). Bir sonraki bağlantıda geçerli olur.</summary>
    public bool PcAudio { get; set; }
    /// <summary>PS5 penceresi ekran dışına gizlensin mi: dublaj açıkken hayır (tarayıcı pencereyi seçebilmeli).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HideStreamWindow => !Dubbing;
    [System.Text.Json.Serialization.JsonIgnore]
    public string AudioVolume => PcAudio ? "100" : "0";
}

public sealed class AppSettings
{
    /// <summary>Ayar dosyasının biçim sürümü. Eski dosyalar yüklenirken <see cref="Migrate"/> ile güncellenir.</summary>
    public int Version { get; set; } = CurrentVersion;
    public const int CurrentVersion = 5;

    // --- Çeviri ---
    // Varsayılan düzen: ana motor bilgisayardaki yerel model (CTranslate2); o çalışamazsa yedek olarak ücretsiz internet çevirisi.
    // Melez mod kapalı: FastEngine burada yalnız yedek görevi görür (bkz. TranslationService.PickFallback).
    public EngineKind MainEngine { get; set; } = EngineKind.LocalGpu;
    public bool HybridEnabled { get; set; }
    public EngineKind FastEngine { get; set; } = EngineKind.MyMemory;
    public string SourceLanguage { get; set; } = "en";
    public string TargetLanguage { get; set; } = "tr";
    public bool UsePacks { get; set; } = true;

    public string GeminiModel { get; set; } = GeminiDefaults.Model;
    /// <summary>DPAPI ile şifrelenmiş anahtar (base64). Düz metin hiç saklanmaz.</summary>
    public string GeminiApiKeyProtected { get; set; } = "";
    public int GeminiMinIntervalMs { get; set; } = 1000;


    public string OpenAiUrl { get; set; } = "http://localhost:1234/v1";
    public string OpenAiModel { get; set; } = "";
    /// <summary>İsteğe bağlı: MyMemory günlük ücretsiz sınırını 5.000'den 50.000 karaktere çıkarır.</summary>
    public string MyMemoryEmail { get; set; } = "";
    public string OpenAiKeyProtected { get; set; } = "";

    // --- Yakalama ve okuma ---
    public CaptureSourceKind Source { get; set; } = CaptureSourceKind.Screen;
    public int MonitorIndex { get; set; }
    public string WindowTitle { get; set; } = "";
    /// <summary>
    /// Varsayılan PaddleOCR: sıkıştırılmış yayın görüntüsünü (PS5, Parsec) ve süslü oyun yazılarını Windows OCR'dan çok
    /// daha temiz okur. Modelleri yoksa ya da çalışamazsa uygulama kendiliğinden Windows OCR'a düşer.
    /// </summary>
    public OcrEngineKind Ocr { get; set; } = OcrEngineKind.Paddle;
    /// <summary>Boşsa otomatik: en-US, yoksa yüklü bir Latin alfabeli dil.</summary>
    public string OcrLanguage { get; set; } = "";
    public bool PaddleUseGpu { get; set; } = true;
    public TextBox Region { get; set; } = new(0.15, 0.72, 0.85, 0.96);
    public int LiveFps { get; set; } = 8;
    public int LiveScreenIntervalMs { get; set; } = 600;

    // --- Görünüm ---
    public double FontScale { get; set; } = 1.0;
    public int BackgroundOpacity { get; set; } = 100;
    public string TextColor { get; set; } = "#FFFFFF";
    public string BackgroundColor { get; set; } = "#0E1218";
    public string FontFamily { get; set; } = "Segoe UI";
    public SubtitlePlacement Placement { get; set; } = SubtitlePlacement.CoverRegion;
    public double BarBottomPercent { get; set; } = 8;
    public double BarFontSize { get; set; } = 30;
    public bool ShowSourceInBar { get; set; }
    /// <summary>Canlı altyazının görünümü (renk, yazı, kenarlık, boyut, konum).</summary>
    public SubtitleStyle Subtitle { get; set; } = new();
    /// <summary>Ayrı altyazı penceresi (ikinci monitör, kasa ekranı).</summary>
    public SubtitleWindowSettings SubtitleWindow { get; set; } = new();
    /// <summary>Oyun içi telefon çevirisi (ayrı alan, ayrı pencere).</summary>
    public PhoneSettings Phone { get; set; } = new();
    /// <summary>Uygulama içi PS5 Uzaktan Oynatma bağlantısı.</summary>
    public RemotePlaySettings RemotePlay { get; set; } = new();
    /// <summary>Programın renk teması (hazır tema + özel renkler).</summary>
    public ThemeSettings Theme { get; set; } = new();
    /// <summary>Tam ekran çevirinin ekranda kalma süresi (sn). 0: kısayola tekrar basılana kadar.</summary>
    public int ScreenTranslateSeconds { get; set; }
    /// <summary>
    /// Ekranı çevir (F9) açık kalsın: tüm ekran sürekli okunur, menü/diyalog değiştikçe yeni çıkan İngilizce yazılar
    /// da çevrilir. Kapalıysa F9 tek seferlik çeviri yapar.
    /// </summary>
    public bool ScreenContinuous { get; set; } = true;
    /// <summary>
    /// Ekranı çevir yalnızca konuşmaları, görevleri ve açıklama metinlerini çevirsin; menü düğmeleri, sekmeler, HUD
    /// etiketleri ve sayılar olduğu gibi kalsın (ekran kalabalıklaşmaz, çeviri daha hızlı).
    /// </summary>
    public bool ScreenStoryOnly { get; set; } = true;
    /// <summary>Algılanan oyun kapanınca açık çeviriler (canlı altyazı, ekranı çevir) kendiliğinden kapansın.</summary>
    public bool StopWhenGameCloses { get; set; } = true;
    /// <summary>
    /// Çeviri katmanı ekranı yakalayan programlarda (Parsec, Sunshine/Moonlight, OBS, Discord yayını) görünsün mü.
    /// Otomatik: bu programlardan biri çalışıyorsa. Görünürken oyun, katman karışmasın diye kendi penceresinden okunur.
    /// </summary>
    public StreamOverlayMode StreamOverlay { get; set; } = StreamOverlayMode.Auto;

    // --- Kısayollar ---
    public string HotkeyScreen { get; set; } = "F9";
    public string HotkeyLive { get; set; } = "F10";
    public string HotkeyLiveScreen { get; set; } = "Ctrl+F10";
    public string HotkeySelectRegion { get; set; } = "Ctrl+F9";
    public string HotkeyToggleOverlay { get; set; } = "Ctrl+Shift+F9";
    public string HotkeyVision { get; set; } = "Ctrl+Alt+F9";
    /// <summary>Basılı tutulduğu sürece Türkçe örtü kalkar, oyunun İngilizce aslı görünür.</summary>
    public string HotkeyShowOriginal { get; set; } = "Ctrl+Shift+Space";
    /// <summary>Canlı altyazıda okuma alanı seçilmemişse oyunun altyazı alanını kendisi bulsun.</summary>
    public bool AutoDetectSubtitle { get; set; } = true;
    // Oyundan çıkmadan altyazıyı büyüt/küçült, yukarı/aşağı taşı.
    public string HotkeySubtitleBigger { get; set; } = "Ctrl+Shift+PageUp";
    public string HotkeySubtitleSmaller { get; set; } = "Ctrl+Shift+PageDown";
    public string HotkeySubtitleUp { get; set; } = "Ctrl+Shift+Up";
    public string HotkeySubtitleDown { get; set; } = "Ctrl+Shift+Down";

    // --- İkinci ekran / OBS ---
    public bool ServerEnabled { get; set; }
    public int ServerPort { get; set; } = 8787;

    // --- Profiller ---
    public List<GameProfile> Profiles { get; set; } = new() { new GameProfile { Id = "genel", Name = "Genel" } };
    /// <summary>Öndeki oyunu tanı, profilini kendiliğinden aç.</summary>
    public bool AutoDetectGame { get; set; } = true;
    /// <summary>Profili olmayan yeni bir oyun algılanınca ona profil oluştur.</summary>
    public bool AutoCreateProfiles { get; set; } = true;

    /// <summary>Oyun algılanınca bilgisayardaki hazır yamalardan uygun olanı o oyuna bağla.</summary>
    public bool AutoSelectPack { get; set; } = true;

    /// <summary>Ana sayfada oyun görüntüsü yerine son diyaloglar gösterilsin (çeviri ve okuma bölgesi etkilenmez).</summary>
    public bool HideHomePreview { get; set; }

    /// <summary>
    /// Hazır yamada olmayan diyalog satırlarını (yalnız İngilizce metin ve oyunun kimliği) topluluk havuzuna gönder;
    /// her gün çevrilip oyunun ek satır yamasına eklenir.
    /// </summary>
    public bool SharePoolLines { get; set; } = true;

    /// <summary>"Bu oyunun hazır yaması yok, havuza katkı?" sorusu sorulmuş oyunlar (oyun kimliği; bir kez sorulur).</summary>
    public List<string> PoolInviteAsked { get; set; } = new();
    /// <summary>Kullanıcının havuza katkıyı istemediği oyunlar: bu oyunların satırları gönderilmez.</summary>
    public List<string> PoolOptOut { get; set; } = new();
    /// <summary>Algılanan oyunun adını kullanıcı düzelttiyse: algılanan kimlik → havuzda kullanılacak ad.</summary>
    public Dictionary<string, string> PoolNames { get; set; } = new();

    /// <summary>Oyun algılanınca canlı ekran çevirisini kendiliğinden başlat.</summary>
    public bool AutoStartLive { get; set; }
    /// <summary>Kullanıcının profilini sildiği programlar: bunlar için yeniden profil açılmaz.</summary>
    public List<string> IgnoredGameProcesses { get; set; } = new();
    public string ActiveProfileId { get; set; } = "genel";

    // --- Çevrimiçi sayaç ---
    /// <summary>Rastgele, kişiye bağlı olmayan kurulum numarası: yalnız "şu an kaç kişi kullanıyor" sayacı için.</summary>
    public string InstallId { get; set; } = "";

    public bool FirstRunDone { get; set; }
    /// <summary>İlk açılış kurulum sihirbazı tamamlandı ya da kapatıldı (Hakkında'dan yeniden açılabilir).</summary>
    public bool SetupWizardDone { get; set; }
    public bool StartMinimized { get; set; }
    /// <summary>Açılışta logo animasyonu.</summary>
    public bool SplashEnabled { get; set; } = true;
    /// <summary>Açılış animasyonunda sinema sesi.</summary>
    public bool SplashSound { get; set; } = true;

    [JsonIgnore]
    public GameProfile ActiveProfile
    {
        get
        {
            var p = Profiles.FirstOrDefault(x => x.Id == ActiveProfileId);
            if (p is null)
            {
                if (Profiles.Count == 0) Profiles.Add(new GameProfile { Id = "genel", Name = "Genel" });
                p = Profiles[0];
                ActiveProfileId = p.Id;
            }
            return p;
        }
    }

    /// <summary>Etkin bölge: profilin bölgesi varsa o, yoksa genel bölge.</summary>
    [JsonIgnore]
    public TextBox EffectiveRegion => ActiveProfile.Region ?? Region;
}

public static class SettingsStore
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DataDirectory
    {
        get
        {
            // Deneme için: OYUNCEVIRMEN_VERI ayrı bir klasör gösterirse uygulama hiç kurulmamış gibi oradan başlar.
            var dir = Environment.GetEnvironmentVariable("OYUNCEVIRMEN_VERI") is { Length: > 0 } custom ? custom
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OyunCevirmen");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsPath => Path.Combine(DataDirectory, "ayarlar.json");

    public static AppSettings Load(string? path = null)
    {
        path ??= SettingsPath;
        foreach (var candidate in new[] { path, path + ".bak" })
        {
            try
            {
                if (!File.Exists(candidate)) continue;
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(candidate), Json);
                if (s is not null)
                {
                    s.Subtitle ??= new SubtitleStyle();
                    s.SubtitleWindow ??= new SubtitleWindowSettings();
                    s.Phone ??= new PhoneSettings();
                    s.RemotePlay ??= new RemotePlaySettings();
                    s.Theme ??= new ThemeSettings();
                    s.Theme.Custom ??= new();
                    Migrate(s);
                    if (s.Profiles.Count == 0) s.Profiles.Add(new GameProfile { Id = "genel", Name = "Genel" });
                    return s;
                }
            }
            catch
            {
                // Bozuk dosya: yedeğe ya da varsayılana düş.
            }
        }
        return new AppSettings();
    }

    /// <summary>Eski sürümlerin varsayılanlarını yenileriyle değiştirir (kullanıcının elle değiştirdiği değerlere dokunmaz).</summary>
    public static void Migrate(AppSettings s)
    {
        if (s.Version < 2)
        {
            // Sürekli tam ekran okuma aralığı 1200 → 600 ms: yeni çıkan yazılar yarım saniye daha erken çevrilir.
            if (s.LiveScreenIntervalMs == 1200) s.LiveScreenIntervalMs = 600;
        }
        if (s.Version < 3)
        {
            // Altyazı penceresinde bir önceki çeviri soluk olarak yeni çevirinin üstünde kalıyordu; artık varsayılan kapalı.
            s.SubtitleWindow.ShowPrevious = false;
        }
        if (s.Version < 4)
        {
            // Canlı altyazı saniyede 4 → 8 kare: yeni altyazı yarı sürede yakalanır (yük yalnız yazı değişince artar).
            if (s.LiveFps == 4) s.LiveFps = 8;
        }
        if (s.Version < 5)
        {
            // Okuyucu Windows OCR → PaddleOCR (bir kez): Windows OCR yayın görüntüsünü harf harf bozuyordu.
            // Paddle çalışamazsa uygulama yine Windows OCR'a düşer; kullanıcı sonradan Windows seçerse dokunulmaz.
            if (s.Ocr == OcrEngineKind.Windows) s.Ocr = OcrEngineKind.Paddle;
        }
        // Ollama kaldırıldı: onu kullanan ayarlar yerel modele ve ücretsiz yedeğe geçer.
        if (s.MainEngine == EngineKind.Ollama) s.MainEngine = EngineKind.LocalGpu;
        if (s.FastEngine == EngineKind.Ollama) s.FastEngine = s.MainEngine == EngineKind.LocalGpu ? EngineKind.MyMemory : EngineKind.LocalGpu;
        s.Version = AppSettings.CurrentVersion;
    }

    public static void Save(AppSettings settings, string? path = null)
    {
        path ??= SettingsPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = JsonSerializer.Serialize(settings, Json);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        if (File.Exists(path)) File.Copy(path, path + ".bak", overwrite: true);
        File.Move(tmp, path, overwrite: true);
    }
}
