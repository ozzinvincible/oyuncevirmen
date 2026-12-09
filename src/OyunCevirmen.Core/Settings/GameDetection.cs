namespace OyunCevirmen.Core.Settings;

/// <summary>Öndeki programın bir oyun olup olmadığına ve hangi profile ait olduğuna karar verir (platformdan bağımsız).</summary>
public static class GameDetection
{
    /// <summary>Tam ekran olsalar da oyun sayılmayan programlar (tarayıcı, sohbet, yayın, ofis, sistem...).</summary>
    private static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "ApplicationFrameHost", "TextInputHost", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost",
        "LockApp", "SystemSettings", "Taskmgr", "mmc", "dwm", "ShellHost",
        "SnippingTool", "ScreenClippingHost", "ScreenSketch", "ShareX", "Greenshot", "Lightshot", "PowerToys.ScreenRuler",
        "PhotosApp", "Microsoft.Photos", "Magnify", "osk",
        "chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "vivaldi", "iexplore", "Arc",
        "Discord", "Slack", "Teams", "ms-teams", "Zoom", "Telegram", "WhatsApp", "Skype", "Signal",
        "obs64", "obs32", "Streamlabs OBS", "XSplit.Core", "Spotify", "vlc", "mpc-hc64", "mpc-hc", "PotPlayerMini64",
        "PotPlayerMini", "wmplayer", "Video.UI", "Microsoft.Media.Player", "mpv",
        "WINWORD", "EXCEL", "POWERPNT", "OUTLOOK", "ONENOTE", "Acrobat", "AcroRd32", "notepad", "Notepad++",
        "Code", "devenv", "rider64", "idea64", "pycharm64", "WindowsTerminal", "powershell", "pwsh", "cmd", "conhost",
        "steam", "steamwebhelper", "EpicGamesLauncher", "GalaxyClient", "EADesktop", "Origin", "upc", "UbisoftConnect",
        "Battle.net", "RiotClientServices", "XboxPcApp", "GameBar", "XboxGameBarWidgets",
        "Claude", "OyunCevirmen", "Photoshop", "Illustrator", "Figma", "blender", "AfterFX", "Premiere Pro", "Resolve",
        // Konsol akışı programları oyunun kendisi değildir (hangi oyunun açık olduğu bilinmez).
        "RemotePlay", "chiaki", "PXPlay", "Moonlight", "Parsec",
        // RGB, donanım ve masaüstü araçları: pencereleri ekranı kaplasa da oyun değildir.
        "SignalRgb", "iCUE", "ArmouryCrate", "ArmouryCrate.UserSessionHelper", "LGHUB", "lghub_ui", "RazerAppEngine", "Razer Synapse",
        "Razer Synapse 3", "MSI Center", "MSIAfterburner", "RTSS", "OpenRGB", "NZXT CAM", "WallpaperEngine", "wallpaper32",
        "wallpaper64", "Rainmeter", "NVIDIA App", "NVIDIA Overlay", "RadeonSoftware", "AMDRSServ", "HWiNFO64", "CPUID HWMonitor",
        "msedgewebview2", "Lively", "Wallpaper Engine",
    };

    /// <summary>Oyun mağazalarının kurulum klasörleri: buradan çalışan program büyük olasılıkla oyundur.</summary>
    private static readonly string[] GameFolders =
    [
        @"\steamapps\common\", @"\steamlibrary\", @"\epic games\", @"\epicgames\", @"\gog galaxy\games\", @"\gog games\", @"\xboxgames\", @"\windowsapps\",
        @"\ubisoft game launcher\games\", @"\ea games\", @"\origin games\", @"\riot games\", @"\battle.net\",
        @"\amazon games\library\", @"\rockstar games\", @"\games\",
    ];

    /// <summary>
    /// Oyun mağazalarının oyun klasörüne bıraktığı işaretler: Epic (.egstore), Steam (steam_api), GOG (goggame-*.info yerine
    /// Galaxy dll'i), Epic Online Services. Klasör adı ne olursa olsun bunlardan biri exe'nin yanında ya da üstünde varsa oyundur.
    /// </summary>
    private static readonly string[] StoreMarkers =
        [".egstore", "steam_api64.dll", "steam_api.dll", "steam_appid.txt", "EOSSDK-Win64-Shipping.dll", "Galaxy64.dll"];

    /// <summary>Exe'nin klasöründe ya da en çok üç üst klasöründe mağaza işareti var mı?</summary>
    private static readonly char[] Sep = ['\\', '/'];

    public static bool HasStoreMarker(string? exePath, Func<string, bool>? exists = null)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        exists ??= p => Directory.Exists(p) || File.Exists(p);
        try
        {
            var dir = Path.GetDirectoryName(exePath);
            for (int up = 0; up < 4 && !string.IsNullOrEmpty(dir); up++)
            {
                if (Path.GetPathRoot(dir)?.TrimEnd(Sep).Length >= dir.TrimEnd(Sep).Length) break; // sürücü kökü
                foreach (var m in StoreMarkers)
                    if (exists(Path.Combine(dir, m))) return true;
                dir = Path.GetDirectoryName(dir);
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Altyazıdan oyun tahmini (yama dizininde cümle arama) bu profile yama bağlayabilir mi? Yalnız oyunu program adından
    /// bilinmeyen profillerde (PS5, Genel, programsız): exe'den tanınan bir PC oyununa başka oyunun yaması bağlanmasın.
    /// </summary>
    public static bool MayGuessPackFromText(GameProfile profile) =>
        profile.Id is ConsoleProfileId or "genel" || profile.Processes.Count == 0 || profile.Processes.All(IsConsoleStreamer);

    /// <summary>Bu program hiçbir zaman oyun sayılmaz mı?</summary>
    public static bool IsNotGame(string process) => NotGames.Contains(process);

    /// <summary>Konsoldan oynanan oyunların (PS5 Remote Play, chiaki-ng) ortak profili.</summary>
    public const string ConsoleProfileId = "ps5";

    /// <summary>
    /// PS5 profilini döndürür, yoksa ekler. Konsoldan oynarken bilgisayarda son açılan oyunun profili (ör. bir başlatıcı)
    /// kalmasın: çeviriler, sözlük ve okuma alanı PS5 oyunlarına ait bu profilde tutulur.
    /// </summary>
    public static GameProfile EnsureConsoleProfile(AppSettings s)
    {
        var p = s.Profiles.FirstOrDefault(x => x.Id == ConsoleProfileId);
        if (p is not null) return p;
        p = new GameProfile { Id = ConsoleProfileId, Name = "PS5" };
        s.Profiles.Add(p);
        return p;
    }

    /// <summary>Konsol görüntüsünü bilgisayara aktaran program mı (chiaki-ng, PS Remote Play, PXPlay)?</summary>
    public static bool IsConsoleStreamer(string process) =>
        process.StartsWith("chiaki", StringComparison.OrdinalIgnoreCase)
        || process.Equals("RemotePlay", StringComparison.OrdinalIgnoreCase)
        || process.Equals("PSRemotePlay", StringComparison.OrdinalIgnoreCase)
        || process.Equals("PXPlay", StringComparison.OrdinalIgnoreCase);

    /// <summary>Program öne gelince açılacak profil (yoksa null).</summary>
    public static GameProfile? MatchProfile(IEnumerable<GameProfile> profiles, string process) =>
        profiles.FirstOrDefault(p => p.Processes.Any(x => x.Equals(process, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Profili olmayan bir program için: oyun mu?</summary>
    /// <param name="process">Program adı (".exe" olmadan).</param>
    /// <param name="exePath">Programın tam yolu (anti-cheat yüzünden okunamamışsa null).</param>
    /// <param name="fullscreen">Penceresi bulunduğu monitörü tamamen kaplıyor mu?</param>
    /// <param name="exists">Dosya/klasör var mı (testler için; varsayılan diskten bakar).</param>
    public static bool IsLikelyGame(string process, string? exePath, bool fullscreen, Func<string, bool>? exists = null)
    {
        if (string.IsNullOrWhiteSpace(process) || NotGames.Contains(process)) return false;
        var path = (exePath ?? "").Replace('/', '\\').ToLowerInvariant();
        if (path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows).ToLowerInvariant() + "\\")) return false;
        // WindowsApps klasörü oyun dışındaki mağaza uygulamalarını da barındırır: orada yalnız tam ekran olan sayılır.
        bool inGameFolder = GameFolders.Any(f => f != @"\windowsapps\" && path.Contains(f));
        return inGameFolder || fullscreen || HasStoreMarker(exePath, exists);
    }

    /// <summary>Profil adı: ürün adı > pencere başlığı > program adı.</summary>
    public static string FriendlyName(string process, string? productName, string? windowTitle)
    {
        static bool Good(string? s) => !string.IsNullOrWhiteSpace(s) && s.Trim().Length is >= 2 and <= 60
                                       && !s.Contains("Microsoft® Windows®", StringComparison.OrdinalIgnoreCase)
                                       && !s.Equals("Unity", StringComparison.OrdinalIgnoreCase)
                                       && !s.Contains("Unreal Engine", StringComparison.OrdinalIgnoreCase);
        if (Good(productName)) return productName!.Trim();
        if (Good(windowTitle)) return windowTitle!.Trim();
        return process;
    }
}
