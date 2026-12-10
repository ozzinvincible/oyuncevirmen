using System.IO;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using OyunCevirmen.Core.Settings;
using Velopack;
using Velopack.Sources;

namespace OyunCevirmen.App.Services;

/// <summary>API anahtarlarını Windows'un kullanıcıya bağlı şifrelemesiyle (DPAPI) saklar.</summary>
public static class Secrets
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("OyunCevirmen.v1");

    public static string Protect(string plain)
    {
        if (string.IsNullOrWhiteSpace(plain)) return "";
        var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain.Trim()), Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(data);
    }

    public static string Unprotect(string protectedValue)
    {
        if (string.IsNullOrWhiteSpace(protectedValue)) return "";
        try
        {
            var data = ProtectedData.Unprotect(Convert.FromBase64String(protectedValue), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(data);
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return "";
        }
    }
}

/// <summary>Basit günlük: %APPDATA%\OyunCevirmen\gunluk.txt (1 MB'ı geçince eskisi .1 olur).</summary>
public static class Log
{
    private static readonly object Lock = new();
    public static string PathName => System.IO.Path.Combine(SettingsStore.DataDirectory, "gunluk.txt");

    public static void Info(string message) => Write("BİLGİ", message);

    public static void Error(string where, Exception e) => Write("HATA", $"{where}: {e}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Lock)
            {
                var path = PathName;
                if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Move(path, path + ".1", true);
                File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {level} {message}{Environment.NewLine}");
            }
        }
        catch (IOException) { }
        Debug.WriteLine(message);
    }
}

/// <summary>
/// Otomatik güncelleme (Velopack + GitHub Releases). Uygulama Velopack kurulumuyla kurulduysa açılışta yeni sürümü
/// ve sonra yarım saatte bir denetler, arka planda indirir; çeviri kullanılmıyorken kendiliğinden kurup yeniden açar.
/// </summary>
public sealed class Updater
{
    private UpdateManager? _manager;
    private UpdateInfo? _pending;
    private bool _downloaded;

    public string CurrentVersion
    {
        get
        {
            try
            {
                var m = Manager();
                if (m?.CurrentVersion is { } v) return v.ToString();
            }
            catch { }
            return typeof(Updater).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        }
    }

    public bool IsInstalled
    {
        get
        {
            try { return Manager()?.IsInstalled == true; }
            catch { return false; }
        }
    }

    public bool UpdateReady => _downloaded && _pending is not null || _previewReady;
    /// <summary>Yeni sürüm bulundu (indiriliyor ya da hazır).</summary>
    public bool UpdateFound => _pending is not null || _previewVersion is not null;
    /// <summary>GitHub'da görülen yeni sürüm (henüz indirilmemiş olabilir; oyun sırasında yalnız haber verilir).</summary>
    public string? AnnouncedVersion { get; private set; }
    /// <summary>Kullanılan sürüm en yeni sürümün en az 3 sürüm gerisinde: güncelleme zorunlu.</summary>
    public bool MustUpdate => AnnouncedVersion is { } v && OyunCevirmen.Core.Update.UpdatePolicy.MustUpdate(v, CurrentVersion);
    /// <summary>Kullanılan sürüm en yeni sürümün kaç sürüm gerisinde (bilinmiyorsa 0).</summary>
    public int ReleasesBehind => AnnouncedVersion is { } v ? OyunCevirmen.Core.Update.UpdatePolicy.ReleasesBehind(v, CurrentVersion) : 0;
    /// <summary>Kullanıcıya gösterilecek bir güncelleme var mı (haber, indirme ya da hazır)?</summary>
    public bool UpdateAnnounced => UpdateFound || AnnouncedVersion is not null;
    /// <summary>İndirme yüzdesi (0-100); indirme sürmüyorsa null.</summary>
    public int? DownloadProgress { get; private set; }

    /// <summary>Yalnız ekran görüntüsü testleri için: kartın durumlarını gerçek indirme olmadan gösterir.</summary>
    internal void PreviewForTest(string version, int? progress, bool announceOnly = false)
    {
        if (announceOnly)
        {
            AnnouncedVersion = version;
            Changed?.Invoke();
            return;
        }
        _previewVersion = version;
        DownloadProgress = progress;
        _previewReady = progress is null;
        Changed?.Invoke();
    }
    private string? _previewVersion;
    private bool _previewReady;
    public string? PendingVersion => _pending?.TargetFullRelease.Version.ToString() ?? _previewVersion ?? AnnouncedVersion;
    /// <summary>Hazır güncellemenin sürüm notları (GitHub sürüm açıklaması); yoksa boş.</summary>
    public string PendingNotes => _pending?.TargetFullRelease.NotesMarkdown?.Trim() ?? "";
    /// <summary>Güncelleme indirilip kurulmaya hazır olunca (arka plan iş parçacığından) tetiklenir.</summary>
    public event Action? Changed;

    private UpdateManager? Manager()
    {
        if (_manager is not null) return _manager;
        var repo = UpdateConfig.Repository;
        if (string.IsNullOrWhiteSpace(repo)) return null;
        // GitHub API'si (GithubSource) aynı internet bağlantısına saatte 60 sorgu tanır; yurt, internet kafe gibi ortak
        // bağlantılarda kolayca dolar ("rate limit exceeded"). Bunun yerine son sürümün dosyaları doğrudan indirme
        // adresinden okunur (github.com/.../releases/latest/download/releases.win.json): sorgu sınırı yoktur.
        var path = RepoPath(repo);
        _manager = path is null
            ? new UpdateManager(new GithubSource(repo, accessToken: null, prerelease: false))
            : new UpdateManager(new Velopack.Sources.SimpleWebSource($"https://github.com/{path}/releases/latest/download/"));
        return _manager;
    }

    // Yönlendirme izlenmez: yanıtın "Location" başlığındaki sürüm etiketi yeterlidir, sayfa indirilmez.
    private static readonly System.Net.Http.HttpClient Http = CreateHttp();
    private bool _probeNewer;

    private static System.Net.Http.HttpClient CreateHttp()
    {
        var h = new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("OyunCevirmen");
        return h;
    }

    /// <summary>
    /// GitHub'da daha yeni bir sürüm yayınlandı mı? Çok hafif bir yoklamadır: github.com/.../releases/latest adresine
    /// gövdesiz (HEAD) istek atılır ve yönlendirdiği sürüm etiketine bakılır. GitHub API'si kullanılmaz, sorgu sınırı
    /// yoktur. Yeni sürüm görülürse asıl denetim ve indirme <see cref="CheckAndDownloadAsync"/> ile yapılır.
    /// </summary>
    public async Task<bool> HasNewReleaseAsync()
    {
        var m = Manager();
        if (m is null || !m.IsInstalled) return false;
        var path = RepoPath(UpdateConfig.Repository);
        if (path is null) return false;
        var tag = await LatestTagAsync(path);
        if (tag is null) return _probeNewer;
        _probeNewer = IsNewer(tag, CurrentVersion);
        var announced = _probeNewer ? tag.TrimStart('v', 'V') : null;
        if (announced != AnnouncedVersion)
        {
            AnnouncedVersion = announced;
            Changed?.Invoke();
        }
        return _probeNewer;
    }

    /// <summary>github.com/sahip/depo/releases/latest'in yönlendirdiği sürüm etiketi ("v1.0.5"); alınamazsa null.</summary>
    public static async Task<string?> LatestTagAsync(string repoPath)
    {
        using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Head, $"https://github.com/{repoPath}/releases/latest");
        using var res = await Http.SendAsync(req);
        var location = res.Headers.Location?.ToString() ?? "";
        int at = location.LastIndexOf("/tag/", StringComparison.Ordinal);
        return at < 0 ? null : Uri.UnescapeDataString(location[(at + 5)..]);
    }

    /// <summary>"v1.0.5" etiketi şu anki sürümden yeni mi?</summary>
    public static bool IsNewer(string tag, string current) =>
        Version.TryParse(tag.TrimStart('v', 'V').Split('-', '+')[0], out var a)
        && Version.TryParse(current.Split('-', '+')[0], out var b) && a > b;

    /// <summary>"https://github.com/sahip/depo(.git)" → "sahip/depo".</summary>
    public static string? RepoPath(string url)
    {
        var m = System.Text.RegularExpressions.Regex.Match(url ?? "", @"github\.com[/:]([^/\s]+)/([^/\s]+?)(?:\.git)?/?$");
        return m.Success ? $"{m.Groups[1].Value}/{m.Groups[2].Value}" : null;
    }

    /// <summary>Denetler ve indirir. Dönen metin kullanıcıya gösterilir.</summary>
    public async Task<string> CheckAndDownloadAsync()
    {
        var m = Manager();
        if (m is null) return "Güncelleme adresi ayarlanmamış (geliştirici sürümü).";
        if (!m.IsInstalled) return "Bu kopya kurulum dosyasıyla kurulmadığı için otomatik güncellenmiyor.";
        try
        {
            _pending = await m.CheckForUpdatesAsync();
            if (_pending is null) return $"Güncel sürümü kullanıyorsunuz ({CurrentVersion}).";
            // Bulunur bulunmaz ana sayfada görünsün; indirme ilerledikçe yüzde güncellenir.
            DownloadProgress = 0;
            Changed?.Invoke();
            int lastShown = 0;
            await m.DownloadUpdatesAsync(_pending, p =>
            {
                DownloadProgress = p;
                if (p - lastShown >= 5) { lastShown = p; Changed?.Invoke(); }
            });
            DownloadProgress = null;
            _downloaded = true;
            Changed?.Invoke();
            return $"Yeni sürüm hazır: {PendingVersion}. Yeniden başlatınca kurulacak.";
        }
        catch (Exception e)
        {
            DownloadProgress = null;
            if (!_downloaded) _pending = null;
            Changed?.Invoke();
            Log.Error("Güncelleme", e);
            return "Güncelleme denetlenemedi: " + e.Message;
        }
    }

    public void ApplyAndRestart(params string[] restartArgs)
    {
        if (_pending is null || _manager is null) return;
        _manager.ApplyUpdatesAndRestart(_pending.TargetFullRelease, restartArgs);
    }

    /// <summary>Yeniden açılan uygulamaya "güncellendi" bildirimi göstermesi için verilen bağımsız değişken.</summary>
    public const string UpdatedArg = "--guncellendi";
    /// <summary>Güncelleme öncesi pencere gizliyse (sistem tepsisinde) yeniden açılınca da gizli kalsın.</summary>
    public const string BackgroundArg = "--arka";

    /// <summary>Uygulama kapanırken indirilmiş güncelleme varsa sessizce kurulsun.</summary>
    public void ApplyOnExit()
    {
        if (_pending is null || _manager is null || !_downloaded) return;
        try { _manager.WaitExitThenApplyUpdates(_pending, silent: true, restart: false); }
        catch (Exception e) { Log.Error("Güncelleme (çıkışta)", e); }
    }
}
