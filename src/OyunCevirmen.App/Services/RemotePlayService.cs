using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using Microsoft.Win32;
using OyunCevirmen.App.Native;
using OyunCevirmen.Core.RemotePlay;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.Services;

/// <summary>
/// Uygulama içinden PS5 Uzaktan Oynatma: Sony girişi ve PIN ile eşleştirme bizde, görüntü çözme işini açık kaynaklı
/// chiaki-ng motoru yapar. Motor ilk kullanımda indirilir, yayın penceresi görev çubuğundan ve ekrandan gizlenir;
/// görüntüsü uygulamanın canlı önizlemesine ve okumaya doğrudan gelir.
/// </summary>
public sealed class RemotePlayService : IDisposable
{
    public const string EngineVersion = "1.10.1";
    private const string EngineZip = "https://github.com/chiaki-ng/chiaki-ng/releases/download/v1.10.1/chiaki-ng-win_x64-MSYS2-portable-1.10.1.zip";
    /// <summary>chiaki-ng ayar profili: kullanıcının kendi chiaki-ng ayarlarına dokunmamak için ayrı.</summary>
    private const string Profile = "OyunCevirmen";

    private readonly Func<AppSettings> _settings;
    private readonly Action _save;
    private readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private Process? _proc;
    private CancellationTokenSource? _cts;
    private string? _enginePath;

    public RemotePlayService(Func<AppSettings> settings, Action save)
    {
        _settings = settings;
        _save = save;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("OyunCevirmen/1.0");
    }

    public event Action? Changed;

    /// <summary>Kullanıcıya gösterilecek son durum.</summary>
    public string Status { get; private set; } = "";
    /// <summary>0..1 indirme ilerlemesi; indirme yoksa -1.</summary>
    public double Progress { get; private set; } = -1;
    public bool Busy { get; private set; }
    public bool Streaming => NativeStreaming || (Window != IntPtr.Zero && _proc is { HasExited: false });

    /// <summary>Uygulama içi görüntü (couchsubs_native.dll) açık ve kare geliyor.</summary>
    public bool NativeStreaming => _native is { Quit: false } n && n.FrameCount > 0;
    private NativeStream? _native;

    /// <summary>Uygulama içi PS5 görüntüsünün en son karesi (yoksa null). Okuma ve önizleme bunu kullanır.</summary>
    public Capture.Frame? LatestFrame() => _native?.Latest();

    /// <summary>Uygulama içi görüntünün şimdiye kadarki kare sayısı (yayın yoksa 0).</summary>
    public long FrameCount => _native?.FrameCount ?? 0;

    /// <summary>Uygulama içi PS5 görüntüsü kare kaynağı olarak (yoksa null).</summary>
    public Capture.IFrameFeed? Feed => _native;

    /// <summary>Uygulama içi görüntü kullanılabilir (DLL var); değilse chiaki-ng motoru indirilir.</summary>
    public static bool InAppVideo => NativeStream.Available;
    /// <summary>Gizli yayın penceresi (okuma bunu kaynak alır).</summary>
    public IntPtr Window { get; private set; }

    public static string BaseDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OyunCevirmen", "RemotePlay");
    private static string EngineDir => Path.Combine(BaseDir, "chiaki-ng-" + EngineVersion);
    private static string SystemEngine => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "chiaki-ng", "chiaki.exe");

    /// <summary>Son durum bir hata mı (kırmızı gösterilir).</summary>
    public bool StatusIsError { get; private set; }

    /// <summary>Hata mesajını durum olarak gösterir ve günlüğe yazar.</summary>
    public void ReportError(string message)
    {
        Log.Info("PS5: " + message);
        StatusIsError = true;
        Status = message;
        Progress = -1;
        Changed?.Invoke();
    }

    /// <summary>Bilgi mesajını durum olarak gösterir.</summary>
    public void ReportStatus(string message) => Set(message);

    private void Set(string status, double progress = -1)
    {
        StatusIsError = false;
        Status = status;
        Progress = progress;
        Changed?.Invoke();
    }

    // ===================== Motor =====================

    /// <summary>İndirilmiş motor, yoksa bilgisayarda kurulu chiaki-ng.</summary>
    public string? EnginePath()
    {
        if (_enginePath is not null && File.Exists(_enginePath)) return _enginePath;
        if (Directory.Exists(EngineDir))
            _enginePath = Directory.EnumerateFiles(EngineDir, "chiaki.exe", SearchOption.AllDirectories).FirstOrDefault();
        _enginePath ??= File.Exists(SystemEngine) ? SystemEngine : null;
        return _enginePath;
    }

    public bool EngineReady => EnginePath() is not null;

    public async Task<string> EnsureEngineAsync(CancellationToken ct)
    {
        if (EnginePath() is { } p) return p;
        Directory.CreateDirectory(BaseDir);
        var zip = Path.Combine(BaseDir, "chiaki-ng.zip.indiriliyor");
        Set("Görüntü motoru indiriliyor (chiaki-ng, yaklaşık 120 MB, yalnız ilk seferde)…", 0);
        try
        {
            using (var res = await _http.GetAsync(EngineZip, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                res.EnsureSuccessStatusCode();
                long total = res.Content.Headers.ContentLength ?? 124_000_000;
                await using var src = await res.Content.ReadAsStreamAsync(ct);
                await using var dst = File.Create(zip);
                var buf = new byte[1 << 16];
                long done = 0;
                var last = DateTime.MinValue;
                int n;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    done += n;
                    if ((DateTime.UtcNow - last).TotalMilliseconds > 200)
                    {
                        last = DateTime.UtcNow;
                        Set($"Görüntü motoru indiriliyor… {done / 1_048_576} / {total / 1_048_576} MB", Math.Min(1, done / (double)total));
                    }
                }
            }
            Set("Görüntü motoru açılıyor…", 1);
            var tmp = EngineDir + ".tmp";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, tmp), ct);
            if (Directory.Exists(EngineDir)) Directory.Delete(EngineDir, true);
            Directory.Move(tmp, EngineDir);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException)
        {
            Log.Error("chiaki-ng indirme", e);
            throw new RemotePlayException("Görüntü motoru indirilemedi: " + e.Message, e);
        }
        finally
        {
            try { File.Delete(zip); } catch (IOException) { }
        }
        _enginePath = null;
        return EnginePath() ?? throw new RemotePlayException("İndirilen pakette chiaki.exe bulunamadı.");
    }

    // ===================== Eşleştirme =====================

    public bool IsPaired => _settings().RemotePlay.IsPaired;

    /// <summary>Sony girişinden gelen hesabı saklar.</summary>
    public void SetAccount(PsnAuth.Account account)
    {
        var rp = _settings().RemotePlay;
        rp.OnlineId = account.OnlineId;
        rp.AccountIdProtected = Secrets.Protect(account.AccountIdBase64);
        _save();
        Set(account.OnlineId.Length > 0 ? $"Sony hesabı bağlandı: {account.OnlineId}" : "Sony hesabı bağlandı.");
    }

    public bool HasAccount => Secrets.Unprotect(_settings().RemotePlay.AccountIdProtected).Length > 0;

    public async Task<RegisteredConsole> PairAsync(string host, string pinText, CancellationToken ct)
    {
        var digits = new string(pinText.Where(char.IsDigit).ToArray());
        if (digits.Length != 8) throw new RemotePlayException("Kod 8 haneli olmalı (PS5 ekranındaki sayı).");
        var account = Secrets.Unprotect(_settings().RemotePlay.AccountIdProtected);
        if (account.Length == 0) throw new RemotePlayException("Önce Sony hesabıyla giriş yapın.");
        Busy = true;
        Set("PS5 ile eşleştiriliyor…");
        try
        {
            var result = await Ps5Registration.RegisterAsync(host, Convert.FromBase64String(account), uint.Parse(digits), ct, m => Log.Info(m));
            var rp = _settings().RemotePlay;
            rp.Host = result.Host;
            rp.Nickname = result.Nickname;
            rp.Mac = result.Mac;
            rp.RegistKeyProtected = Secrets.Protect(result.RegistKey);
            rp.MorningProtected = Secrets.Protect(result.MorningBase64);
            _save();
            Set($"Eşleştirildi: {result.Nickname}. Artık \"Görüntüyü aktar\"a basabilirsiniz.");
            return result;
        }
        finally
        {
            Busy = false;
            Changed?.Invoke();
        }
    }

    public void Forget()
    {
        Stop();
        _settings().RemotePlay = new RemotePlaySettings();
        _save();
        Set("PS5 eşleştirmesi silindi.");
    }

    // ===================== Yayın =====================

    /// <summary>Konsolu (gerekirse uyandırıp) bağlar, gizli yayın penceresini açar.</summary>
    public async Task StartAsync(CancellationToken ct = default)
    {
        if (Streaming || Busy) return;
        var rp = _settings().RemotePlay;
        if (!rp.IsPaired) throw new RemotePlayException("Önce PS5'i eşleştirin.");
        var registKey = Secrets.Unprotect(rp.RegistKeyProtected);
        var morning = Secrets.Unprotect(rp.MorningProtected);
        if (registKey.Length == 0 || morning.Length == 0) throw new RemotePlayException("Eşleştirme bilgisi okunamadı; PS5'i yeniden eşleştirin.");

        Busy = true;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = _cts.Token;
        try
        {
            // Görüntü doğrudan uygulamanın içine gelir (ayrı program yok). Dublajda capiche.gg'nin seçeceği pencere
            // UI.StreamWindow'dur; chiaki-ng yalnız kütüphane yüklenemezse kullanılır.
            if (NativeStream.Available)
            {
                await WakeIfNeededAsync(rp.Host, registKey, rp.WakeConsole, token);
                await StartNativeAsync(rp, registKey, Convert.FromBase64String(morning), token);
                return;
            }
            var exe = await EnsureEngineAsync(token);
            await WakeIfNeededAsync(rp.Host, registKey, rp.WakeConsole, token);
            PrepareProfile(registKey, Convert.FromBase64String(morning), rp.Mac, rp.AudioVolume);

            await LaunchAsync(exe, ["--profile", Profile, "--exit-app-on-stream-exit", "stream", HostNickname, rp.Host],
                rp.Nickname.Length > 0 ? rp.Nickname : "PS5", rp.HideStreamWindow, token, rp.Dubbing);
        }
        catch
        {
            KillProcess();
            StopNative();
            throw;
        }
        finally
        {
            Busy = false;
            Changed?.Invoke();
        }
    }

    private async Task StartNativeAsync(RemotePlaySettings rp, string registKey, byte[] morning, CancellationToken token)
    {
        var accountId = Convert.FromBase64String(Secrets.Unprotect(rp.AccountIdProtected));
        var label = rp.Nickname.Length > 0 ? rp.Nickname : "PS5";
        Set("PS5'e bağlanılıyor…");
        // Bağlantı reddedilirse (PS5 yeni uyandı) birkaç kez daha denenir.
        for (int attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            // Dublajda görüntü ayrı pencerede izlenir: daha akıcı olsun diye saniyede 30 kare (okuma için 12 yeter).
            int fps = rp.Dubbing ? 30 : 12;
            var s = await Task.Run(() => NativeStream.Start(rp.Host, registKey, morning, accountId, fps), token);
            _native = s;
            var end = DateTime.UtcNow.AddSeconds(30);
            while (s.FrameCount == 0 && !s.Quit && DateTime.UtcNow < end)
            {
                if (s.Connected) Set("PS5'e bağlanıldı, görüntü bekleniyor…");
                await Task.Delay(250, token);
            }
            if (s.FrameCount > 0 && !s.Quit) break;
            var why = s.QuitReason ?? "PS5'ten görüntü gelmedi. PS5 açık ve Uzaktan Oynatma etkin mi? Olmazsa eşleştirmeyi silip yeniden eşleştirin.";
            StopNative();
            if (attempt < 2 && why.StartsWith("PS5 bağlantıyı kabul etmedi"))
            {
                await Task.Delay(3000, token);
                continue;
            }
            throw new RemotePlayException(why);
        }
        var stream = _native!;
        stream.Closed += reason =>
        {
            if (!ReferenceEquals(stream, _native)) return;
            Set(reason.StartsWith("Görüntü aktarımı durduruldu") ? reason : reason + " Yeniden bağlanmak için PS5'te başlat'a basın.");
        };
        Log.Info("PS5 görüntüsü uygulama içinde aktarılıyor (couchsubs_native).");
        Set($"Görüntü aktarılıyor: {label}");
    }

    private void StopNative()
    {
        var n = _native;
        _native = null;
        n?.Dispose();
    }

    private async Task LaunchAsync(string exe, string[] args, string label, bool embedded, CancellationToken token, bool dubbing = false)
    {
        Set("PS5'e bağlanılıyor…");
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        var proc = Process.Start(psi) ?? throw new RemotePlayException("Görüntü motoru başlatılamadı.");
        _proc = proc;
        try { ChildJob.Attach(proc); }
        catch (InvalidOperationException) { }
        proc.EnableRaisingEvents = true;
        proc.Exited += (_, _) => OnExited(proc);

        var hwnd = await WaitForWindowAsync(proc, TimeSpan.FromSeconds(25), token);
        if (hwnd == IntPtr.Zero) throw new RemotePlayException("Yayın penceresi açılmadı. PS5'te Uzaktan Oynatma açık mı?");
        _revealed = false;
        if (embedded) Hide(hwnd);
        else if (dubbing) ShowNormal(hwnd);

        // Pencere bağlantı kurulmadan da açılıyor: görüntü gerçekten gelene kadar bekle.
        Set("PS5'e bağlanıldı, görüntü bekleniyor…");
        var end = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (proc.HasExited) throw new RemotePlayException("PS5 bağlantıyı kapattı. Konsolda Uzaktan Oynatma açık mı, eşleştirme hâlâ geçerli mi?");
            // chiaki görüntü gelince pencereyi kendisi büyütüp ekrana getirebilir: gizli kalsın.
            KeepHidden(hwnd);
            if (Capture.ScreenCapture.TryPrintWindow(hwnd) is { } f
                && !Core.Pipeline.FrameSignature.IsBlank(Core.Pipeline.FrameSignature.Compute(f.Pixels, f.Width, f.Height, f.Stride)))
                break;
            if (DateTime.UtcNow > end)
            {
                Log.Info("PS5: 30 sn içinde görüntü gelmedi; chiaki-ng günlüğü: %APPDATA%\\Chiaki\\Chiaki\\log");
                throw new RemotePlayException("PS5'ten görüntü gelmedi. PS5 açık ve Uzaktan Oynatma etkin mi? Olmazsa eşleştirmeyi silip yeniden eşleştirin.");
            }
            await Task.Delay(500, token);
        }
        Window = hwnd;
        _ = WatchHiddenAsync(proc, hwnd);
        if (dubbing)
            Set($"Görüntü aktarılıyor: {label}. Türkçe dublaj için capiche.gg'de \"Motoru çalıştır\" › chiaki penceresini seçin; PS5 penceresini küçültmeyin.");
        else Set($"Görüntü aktarılıyor: {label}");
    }

    /// <summary>Geliştirme denemesi: bilgisayarda kurulu chiaki-ng'de kayıtlı bir konsolla aynı gizli akışı çalıştırır.</summary>
    internal async Task StartWithInstalledChiakiAsync(string nickname, string host, CancellationToken ct)
    {
        if (!File.Exists(SystemEngine)) throw new RemotePlayException("chiaki-ng kurulu değil.");
        Busy = true;
        try { await LaunchAsync(SystemEngine, ["--exit-app-on-stream-exit", "stream", nickname, host], nickname, true, ct); }
        catch { KillProcess(); throw; }
        finally { Busy = false; Changed?.Invoke(); }
    }

    public void Stop()
    {
        _cts?.Cancel();
        if (_native is not null)
        {
            StopNative();
            Set("Görüntü aktarımı durduruldu.");
            return;
        }
        if (_proc is null && Window == IntPtr.Zero) return;
        KillProcess();
        Window = IntPtr.Zero;
        Set("Görüntü aktarımı durduruldu.");
    }

    private void OnExited(Process proc)
    {
        if (!ReferenceEquals(proc, _proc)) return;
        bool wasStreaming = Window != IntPtr.Zero;
        _proc = null;
        Window = IntPtr.Zero;
        if (wasStreaming) Set("PS5 bağlantısı kapandı. Yeniden bağlanmak için \"Görüntüyü aktar\"a basın.");
        else Changed?.Invoke();
    }

    private void KillProcess()
    {
        var p = _proc;
        _proc = null;
        if (p is null) return;
        try
        {
            if (!p.HasExited)
            {
                p.CloseMainWindow();
                if (!p.WaitForExit(2500)) p.Kill(true);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        p.Dispose();
    }

    private async Task WakeIfNeededAsync(string host, string registKey, bool wake, CancellationToken ct)
    {
        Set("PS5 aranıyor…");
        var found = await Ps5Discovery.SearchAsync(TimeSpan.FromSeconds(1.5), host, ct);
        var console = found.FirstOrDefault(c => c.Address == host);
        if (console is null)
        {
            if (found.FirstOrDefault(c => c.IsPs5) is { } other)
            {
                // Konsolun adresi değişmiş (modem yeni adres vermiş): yeni adresi kullan.
                _settings().RemotePlay.Host = other.Address;
                _save();
                host = other.Address;
                console = other;
            }
            else throw new RemotePlayException("PS5 ağda bulunamadı. Açık mı (ya da dinlenme modunda mı) ve bilgisayarla aynı ağda mı?");
        }
        if (console.Awake) return;
        if (!wake) throw new RemotePlayException("PS5 dinlenme modunda. Açıp yeniden deneyin.");
        Set("PS5 dinlenme modundan uyandırılıyor…");
        for (int i = 0; i < 30; i++)
        {
            if (i % 5 == 0) await Ps5Discovery.WakeAsync(host, registKey, ct);
            await Task.Delay(1000, ct);
            var again = await Ps5Discovery.SearchAsync(TimeSpan.FromSeconds(0.8), host, ct);
            if (again.Any(c => c.Address == host && c.Awake))
            {
                await Task.Delay(2500, ct); // Uzaktan Oynatma servisi açılışta birkaç saniye geç hazır oluyor
                return;
            }
        }
        throw new RemotePlayException("PS5 uyandırılamadı. Ayarlar > Sistem > Güç Tasarrufu > Dinlenme Modunda Kullanılabilen Özellikler > İnternete Bağlı Kal açık olmalı.");
    }

    /// <summary>Motorun kendi ayar profilinde konsol bu adla kayıtlı olur.</summary>
    private const string HostNickname = "OyunCevirmen-PS5";

    /// <summary>
    /// Bizim chiaki-ng profilimizi hazırlar: pencerede (tam ekran değil), OpenGL ile çizsin (Vulkan görüntüsü gizli
    /// pencereden okunamıyor), sesi kapalı olsun. Eşleştirilen PS5'i de profile PS5 olarak kaydeder: motor anahtarlarla
    /// (--registkey/--morning) başlatılınca konsolu PS4 sanıp PS5'in sürüm yanıtını tanımıyor ve hiç bağlanamıyor.
    /// Kayıt chiaki-ng'nin kendi biçimindedir (Qt QSettings, Windows kayıt defteri).
    /// </summary>
    internal static void PrepareProfile(string registKey, byte[] morning, string mac, string audioVolume)
    {
        try
        {
            var root = $@"Software\Chiaki\Chiaki-{Profile}";
            using (var key = Registry.CurrentUser.CreateSubKey(root + @"\settings"))
            {
                void Default(string name, string value)
                {
                    if (key.GetValue(name) is null) key.SetValue(name, value);
                }
                key.SetValue("window_type", "Selected Resolution");
                key.SetValue("fullscreen", "false");
                key.SetValue("render_backend", "opengl");
                key.SetValue("audio_volume", audioVolume);
                Default("remote_play_ask", "false");
                Default("add_steam_shortcut_ask", "false");
                Default("resolution_local_ps5", "1080p");
            }

            Registry.CurrentUser.DeleteSubKeyTree(root + @"\registered_hosts", throwOnMissingSubKey: false);
            using (var hosts = Registry.CurrentUser.CreateSubKey(root + @"\registered_hosts"))
            {
                hosts.SetValue("size", 1, RegistryValueKind.DWord);
                using var h = hosts.CreateSubKey("1");
                var regist = new byte[16];
                var rk = System.Text.Encoding.ASCII.GetBytes(registKey);
                Array.Copy(rk, regist, Math.Min(rk.Length, regist.Length));
                byte[] macBytes;
                try { macBytes = Convert.FromHexString(mac); } catch (FormatException) { macBytes = []; }
                if (macBytes.Length != 6) macBytes = new byte[6];
                h.SetValue("target", 1000100, RegistryValueKind.DWord); // CHIAKI_TARGET_PS5_1
                foreach (var n in new[] { "ap_ssid", "ap_bssid", "ap_key", "ap_name", "console_pin" }) h.SetValue(n, "");
                h.SetValue("server_nickname", HostNickname);
                WriteQtBytes(h, "server_mac", macBytes);
                WriteQtBytes(h, "rp_regist_key", regist);
                h.SetValue("rp_key_type", 0, RegistryValueKind.DWord);
                WriteQtBytes(h, "rp_key", morning);
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            Log.Error("chiaki-ng profili", e);
            throw new RemotePlayException("Görüntü motorunun ayarları yazılamadı: " + e.Message, e);
        }
    }

    /// <summary>
    /// Qt'nin QByteArray'i Windows kayıt defterine yazdığı biçim: "@ByteArray(" + baytlar (Latin-1) + ")". İçinde
    /// sıfır baytı varsa UTF-16 REG_BINARY, yoksa REG_SZ.
    /// </summary>
    internal static void WriteQtBytes(RegistryKey key, string name, byte[] bytes)
    {
        var s = "@ByteArray(" + new string(bytes.Select(b => (char)b).ToArray()) + ")";
        if (s.Contains('\0')) key.SetValue(name, System.Text.Encoding.Unicode.GetBytes(s), RegistryValueKind.Binary);
        else key.SetValue(name, s, RegistryValueKind.String);
    }

    private static async Task<IntPtr> WaitForWindowAsync(Process proc, TimeSpan timeout, CancellationToken ct)
    {
        var end = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < end)
        {
            ct.ThrowIfCancellationRequested();
            if (proc.HasExited) throw new RemotePlayException("PS5 bağlantıyı kabul etmedi. Konsolda Uzaktan Oynatma açık mı, eşleştirme hâlâ geçerli mi?");
            proc.Refresh();
            if (proc.MainWindowHandle != IntPtr.Zero) return proc.MainWindowHandle;
            // Sık bak: pencere ekranda belirdiği an gizlensin (kocaman pencere görünmesin).
            await Task.Delay(40, ct);
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// Pencereyi görev çubuğundan ve Alt+Tab'den çıkarır, bütün ekranların dışına 1920x1080 boyutunda taşır. Pencere
    /// açık kaldığı için PrintWindow görüntüsünü almaya devam eder.
    /// </summary>
    /// <summary>Kullanıcı "pencereyi göster" dedi: aktarım bitene kadar yeniden gizlenmez.</summary>
    private volatile bool _revealed;

    /// <summary>Görüntü gizli pencereden aktarılıyor (oyun bilgisayar ekranında görünmüyor, TV'de oynanıyor).</summary>
    public bool StreamHidden => NativeStreaming || (Window != IntPtr.Zero && !_revealed && _settings().RemotePlay.HideStreamWindow);

    /// <summary>Gizli kalması gereken pencere ekrana çıktıysa yeniden ekran dışına taşır.</summary>
    private void KeepHidden(IntPtr hwnd)
    {
        if (_revealed || !_settings().RemotePlay.HideStreamWindow || !Win32.GetWindowRect(hwnd, out var r)) return;
        if (Capture.ScreenCapture.IsOnScreen(r)) Hide(hwnd);
    }

    /// <summary>Aktarım sürdükçe pencerenin gizli kalmasını denetler (dublaj açılırsa dokunmaz).</summary>
    private async Task WatchHiddenAsync(Process proc, IntPtr hwnd)
    {
        try
        {
            while (!proc.HasExited && Window == hwnd)
            {
                KeepHidden(hwnd);
                await Task.Delay(1000);
            }
        }
        catch (InvalidOperationException) { } // aktarım kapandı, süreç nesnesi bırakıldı
        catch (Exception e) { Log.Error("PS5 penceresi gizleme", e); }
    }

    public static void Hide(IntPtr hwnd)
    {
        const int WS_EX_APPWINDOW = 0x40000;
        var ex = Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE).ToInt64();
        Win32.SetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE, new IntPtr((ex | Win32.WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW));
        var vs = System.Windows.Forms.SystemInformation.VirtualScreen;
        // İstemci alanı 1920x1080 olsun diye çerçeve payı ekle.
        Win32.GetWindowRect(hwnd, out var wr);
        Win32.GetClientRect(hwnd, out var cr);
        int fw = Math.Max(0, wr.Width - cr.Width), fh = Math.Max(0, wr.Height - cr.Height);
        Win32.SetWindowPos(hwnd, IntPtr.Zero, vs.Left - 1920 - fw - 400, vs.Top + 40, 1920 + fw, 1080 + fh,
            Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | 0x20 /* SWP_FRAMECHANGED */);
    }

    /// <summary>Türkçe dublaj sitesi (ücretsiz; ekrandaki İngilizce altyazıyı okuyup Türkçe seslendirir).</summary>
    public const string DubbingUrl = "https://capiche.gg/tr";

    public static void OpenDubbingSite()
    {
        try { Process.Start(new ProcessStartInfo(DubbingUrl) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) { Log.Error("capiche.gg açılamadı", e); }
    }

    /// <summary>
    /// Dublaj için: pencere görev çubuğunda görünen, küçültülmemiş normal bir pencere olur (tarayıcının pencere seçicisi
    /// gizli araç pencerelerini listelemez). Ana ekranın çalışma alanına 1280x720 görüntüyle konur, odak çalınmaz.
    /// </summary>
    public static void ShowNormal(IntPtr hwnd)
    {
        const int WS_EX_APPWINDOW = 0x40000, SW_SHOWNOACTIVATE = 4;
        var ex = Win32.GetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE).ToInt64();
        Win32.SetWindowLongPtr(hwnd, Win32.GWL_EXSTYLE, new IntPtr((ex & ~(long)Win32.WS_EX_TOOLWINDOW) | WS_EX_APPWINDOW));
        var area = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
        Win32.GetWindowRect(hwnd, out var wr);
        Win32.GetClientRect(hwnd, out var cr);
        int fw = Math.Max(0, wr.Width - cr.Width), fh = Math.Max(0, wr.Height - cr.Height);
        int w = Math.Min(1280 + fw, area.Width), h = Math.Min(720 + fh, area.Height);
        Win32.SetWindowPos(hwnd, IntPtr.Zero, area.Left + 60, area.Top + 60, w, h, Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | 0x20);
        Win32.ShowWindow(hwnd, SW_SHOWNOACTIVATE);
    }

    /// <summary>Gizli pencereyi geri getirir (kullanıcı görmek ya da kumanda bağlamak isterse).</summary>
    public void Reveal()
    {
        if (Window == IntPtr.Zero) return;
        _revealed = true;
        var area = System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
        Win32.SetWindowPos(Window, IntPtr.Zero, area.Left + 80, area.Top + 80, Math.Min(1280, area.Width - 160), Math.Min(760, area.Height - 160),
            Win32.SWP_NOZORDER | Win32.SWP_SHOWWINDOW);
    }

    public void Dispose()
    {
        _cts?.Cancel();
        StopNative();
        KillProcess();
        _http.Dispose();
    }
}
