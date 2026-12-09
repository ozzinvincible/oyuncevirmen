using System.Diagnostics;
using System.Windows.Threading;
using OyunCevirmen.App.Native;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.Services;

/// <summary>
/// Öndeki pencereyi iki saniyede bir kontrol eder. Profili olan bir oyun öne gelince o profili açar; profili olmayan
/// yeni bir oyun (oyun klasöründen ya da tam ekran çalışan) algılanınca ona profil oluşturur.
/// Oyundan çıkınca profil değişmez: alt-tab ile çeviri ayarları kaybolmasın.
/// </summary>
public sealed class GameDetector : IDisposable
{
    private readonly AppController _c;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<uint, (string Name, string? Path, string? Product)> _processInfo = new();
    private string? _candidate;
    private int _candidateTicks;
    /// <summary>Algılanan oyunun süreci (kapandığını anlamak için).</summary>
    private (uint Pid, string Name)? _game;

    /// <summary>En son algılanan oyunun adı (yoksa null).</summary>
    public string? CurrentGame { get; private set; }

    public event Action? Changed;

    public GameDetector(AppController controller, Dispatcher dispatcher)
    {
        _c = controller;
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => Tick(), dispatcher);
        RemoveFalseDetections();
    }

    /// <summary>Eski sürümün yanlışlıkla oyun sandığı programlara (Ekran Alıntısı Aracı gibi) açtığı boş profilleri temizler.</summary>
    private void RemoveFalseDetections()
    {
        var s = _c.Settings;
        var wrong = s.Profiles.Where(p => p.Id != "genel" && p.Processes.Count > 0 && p.Processes.All(GameDetection.IsNotGame)
                                          && string.IsNullOrWhiteSpace(p.PackPath) && string.IsNullOrWhiteSpace(p.Context) && p.Glossary.Count == 0).ToList();
        if (wrong.Count == 0) return;
        foreach (var p in wrong) s.Profiles.Remove(p);
        if (s.Profiles.All(p => p.Id != s.ActiveProfileId)) s.ActiveProfileId = s.Profiles.FirstOrDefault()?.Id ?? "genel";
        _c.SaveSettings();
    }

    public void Start() => _timer.Start();

    private void Tick()
    {
        var s = _c.Settings;
        CheckGameClosed();
        if (!s.AutoDetectGame) return;
        // PS5 oynanırken oyun konsolda: bilgisayarda öndeki program (RGB aracı, tarayıcı...) oyun sanılmasın.
        if (_c.RemotePlay.Streaming) { _candidate = null; UseConsoleProfile(); return; }
        try
        {
            var hwnd = Win32.GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return;
            Win32.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0 || pid == Environment.ProcessId) return;
            var (name, path, product) = Describe(pid);
            if (string.IsNullOrEmpty(name)) return;
            // Dışarıdan açılmış chiaki-ng / PS Remote Play öndeyse oyun konsolda: PS5 profili.
            if (GameDetection.IsConsoleStreamer(name)) { _candidate = null; UseConsoleProfile(); return; }

            // Kısa alt-tab'lerde profil oynamasın: aynı program iki kontrol üst üste öndeyse karar ver.
            if (!string.Equals(_candidate, name, StringComparison.OrdinalIgnoreCase)) { _candidate = name; _candidateTicks = 1; return; }
            if (++_candidateTicks != 2) return;

            var profile = GameDetection.MatchProfile(s.Profiles, name);
            if (profile is null)
            {
                if (!s.AutoCreateProfiles || s.IgnoredGameProcesses.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
                if (!GameDetection.IsLikelyGame(name, path, IsFullscreen(hwnd))) return;
                profile = new GameProfile { Name = GameDetection.FriendlyName(name, product, Win32.WindowTitle(hwnd)), Processes = { name } };
                s.Profiles.Add(profile);
                _c.SaveSettings();
                Announce(profile, name, product, isNew: true);
            }
            else if (profile.Id != s.ActiveProfileId)
            {
                Announce(profile, name, product, isNew: false);
            }
            _game = (pid, name);
            if (CurrentGame != profile.Name)
            {
                CurrentGame = profile.Name;
                Changed?.Invoke();
            }
        }
        catch (Exception e)
        {
            Log.Error("Oyun algılama", e);
        }
    }

    /// <summary>Algılanan oyunun süreci bittiyse açık çevirileri kapatır (ayar açıksa).</summary>
    private void CheckGameClosed()
    {
        if (_game is not { } g || IsRunning(g.Pid, g.Name)) return;
        _game = null;
        _candidate = null;
        var name = CurrentGame;
        CurrentGame = null;
        Changed?.Invoke();
        Log.Info($"Oyun kapandı: {name} ({g.Name}).");
        if (_c.Settings.StopWhenGameCloses && (_c.IsActive || _c.LiveRunning))
        {
            _c.StopAll();
            _c.Status($"{name ?? "Oyun"} kapandı; çeviri durduruldu.", overlaySeconds: 3);
        }
    }

    /// <summary>Süreç hâlâ çalışıyor mu? Aynı numarayı alan başka bir program oyun sayılmaz.</summary>
    internal static bool IsRunning(uint pid, string name)
    {
        try
        {
            using var p = Process.GetProcessById((int)pid);
            return !p.HasExited && string.Equals(p.ProcessName, name, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch { return true; }
    }

    private void UseConsoleProfile()
    {
        var s = _c.Settings;
        if (s.ActiveProfileId != GameDetection.ConsoleProfileId)
        {
            GameDetection.EnsureConsoleProfile(s);
            _c.SwitchProfile(GameDetection.ConsoleProfileId);
        }
        if (CurrentGame != "PS5")
        {
            CurrentGame = "PS5";
            Changed?.Invoke();
        }
    }

    private void Announce(GameProfile profile, string process, string? product, bool isNew)
    {
        var pack = _c.AutoAttachPack(profile, process, product);
        _c.SwitchProfile(profile.Id);
        var s = _c.Settings;
        var packNote = pack is not null ? $" Hazır yama bulundu: {pack.GameTitle}."
                     : !string.IsNullOrWhiteSpace(profile.PackPath) ? " Hazır yaması yükleniyor." : "";
        if (s.AutoStartLive && !_c.LiveScreenRunning)
        {
            _c.Status($"Oyun algılandı: {profile.Name}.{packNote} Canlı çeviri başladı (durdurmak için {s.HotkeyLiveScreen}).", overlaySeconds: 5);
            _c.ToggleLiveScreen();
        }
        else
        {
            _c.Status($"{(isNew ? "Yeni oyun" : "Oyun")} algılandı: {profile.Name}.{packNote} Çevirmek için {s.HotkeyScreen}, canlı çeviri için {s.HotkeyLiveScreen}.", overlaySeconds: 6);
        }
    }

    private (string Name, string? Path, string? Product) Describe(uint pid)
    {
        if (_processInfo.TryGetValue(pid, out var known)) return known;
        string name = "", path = "", product = "";
        try
        {
            using var p = Process.GetProcessById((int)pid);
            name = p.ProcessName;
            // Anti-cheat ya da yönetici olarak çalışan oyunlarda yol okunamayabilir; o zaman yalnız tam ekran ölçütü kalır.
            try { path = p.MainModule?.FileName ?? ""; } catch { }
            if (path.Length > 0)
            {
                try { var v = FileVersionInfo.GetVersionInfo(path); product = v.ProductName ?? v.FileDescription ?? ""; } catch { }
            }
        }
        catch { }
        var info = (name, path.Length > 0 ? path : null, product.Length > 0 ? product : null);
        if (_processInfo.Count > 200) _processInfo.Clear();
        if (name.Length > 0) _processInfo[pid] = info;
        return info;
    }

    /// <summary>Pencere bulunduğu monitörü tamamen kaplıyor mu (tam ekran ya da kenarlıksız tam ekran)?</summary>
    private static bool IsFullscreen(IntPtr hwnd)
    {
        if (!Win32.GetWindowRect(hwnd, out var r)) return false;
        var screen = System.Windows.Forms.Screen.FromHandle(hwnd).Bounds;
        return r.Left <= screen.Left && r.Top <= screen.Top && r.Right >= screen.Right && r.Bottom >= screen.Bottom;
    }

    public void Dispose() => _timer.Stop();
}
