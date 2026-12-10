using System.Net.Http;
using OyunCevirmen.Core.RemotePlay;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.Services;

/// <summary>
/// "PS5'te açık oyunu tanı": Sony'nin yenileme anahtarıyla PSN çevrimiçi durumunu okur. Anahtar DPAPI ile şifreli
/// saklanır; geçersizleşirse silinir ve kullanıcıdan yeniden giriş istenir.
/// </summary>
public sealed class PsnPresenceService
{
    private static readonly HttpClient Http = CreateHttp();
    private readonly Func<AppSettings> _settings;
    private readonly Action _save;
    private string? _access;
    private DateTime _accessUntil;

    public PsnPresenceService(Func<AppSettings> settings, Action save)
    {
        _settings = settings;
        _save = save;
    }

    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("OyunCevirmen");
        return h;
    }

    public bool Enabled => _settings().RemotePlay is { PresenceTokenProtected.Length: > 0, PresenceAccountId.Length: > 0 } rp
                           && rp.PresenceClientVersion >= PsnAuth.ClientVersion;

    /// <summary>
    /// PS5 hesabı bağlı ama oyun tanıma kapalı: bu özellikten önce (ya da eski giriş izniyle) giriş yapılmış.
    /// Kullanıcıdan bir kez yeniden giriş istenir.
    /// </summary>
    public bool NeedsRelogin(bool hasAccount) => hasAccount && !Enabled;

    /// <summary>Son denemenin sonucu (arayüzde gösterilir).</summary>
    private string _status = "";
    /// <summary>Son durum; değiştiğinde günlüğe de yazılır (sorun bildiriminde neden tanınmadığı görünsün).</summary>
    public string Status
    {
        get => _status;
        private set
        {
            if (value == _status) return;
            if (value.Length > 0) Log.Info("PS5 oyun tanıma (PSN): " + value);
            _status = value;
            StatusChanged?.Invoke();
        }
    }

    /// <summary>Durum yazısı değişti (arka plandan da çağrılabilir).</summary>
    public event Action? StatusChanged;

    /// <summary>Girişten gelen hesabı açık oyunu tanımak için saklar.</summary>
    public bool Connect(PsnAuth.Account account)
    {
        if (string.IsNullOrEmpty(account.RefreshToken) || account.UserId.Length == 0) return false;
        var rp = _settings().RemotePlay;
        rp.PresenceTokenProtected = Secrets.Protect(account.RefreshToken);
        rp.PresenceAccountId = account.UserId;
        rp.PresenceOnlineId = account.OnlineId;
        rp.PresenceClientVersion = PsnAuth.ClientVersion;
        _access = null;
        _save();
        Status = "Bağlandı; PS5'te açık oyun birazdan okunur.";
        return true;
    }

    /// <summary>Oturum anahtarının yalnız son 6 karakteri (arayüzde gösterilir; anahtarın tamamı hiç gösterilmez).</summary>
    public string TokenHint()
    {
        try
        {
            var t = Secrets.Unprotect(_settings().RemotePlay.PresenceTokenProtected);
            return t.Length < 10 ? "••••" : "••••••" + t[^6..];
        }
        catch { return "••••"; }
    }

    public void Disconnect()
    {
        var rp = _settings().RemotePlay;
        rp.PresenceTokenProtected = "";
        rp.PresenceAccountId = "";
        rp.PresenceOnlineId = "";
        rp.PresencePlayerId = "";
        _access = null;
        _save();
        Status = "";
    }

    /// <summary>PS5'te oynanan oyun; okunamazsa ya da kimse oynamıyorsa null.</summary>
    public async Task<GameIdentity?> PlayingAsync(CancellationToken ct = default)
    {
        if (!Enabled) return null;
        var rp = _settings().RemotePlay;
        try
        {
            if (_access is null || DateTime.UtcNow >= _accessUntil)
            {
                var (access, refresh) = await PsnAuth.RefreshAsync(Http, Secrets.Unprotect(rp.PresenceTokenProtected), ct);
                _access = access;
                _accessUntil = DateTime.UtcNow.AddMinutes(50);
                if (!string.IsNullOrEmpty(refresh))
                {
                    rp.PresenceTokenProtected = Secrets.Protect(refresh);
                    _save();
                }
            }
            var playing = await PsnPresence.PlayingAsync(Http, _access, rp.PresenceAccountId, ct);
            var chosen = PsnPresence.Choose(playing, rp.PresenceAccountId, rp.PresencePlayerId);
            if (chosen is null)
            {
                Status = playing.Count == 0 ? "PSN'de PS5'te oyun oynayan görünmüyor (ana hesabın çevrimiçi durumu arkadaşlara açık mı?)."
                                            : "PSN'de birden fazla hesap farklı oyun oynuyor; hangisi olduğu seçilemedi.";
                return null;
            }
            if (chosen.AccountId != rp.PresencePlayerId)
            {
                rp.PresencePlayerId = chosen.AccountId;
                _save();
            }
            Status = $"PSN: {chosen.TitleName}";
            return PsnPresence.Identity(chosen);
        }
        catch (PsnSessionExpiredException e)
        {
            Log.Info("PSN oturumu geçersiz; açık oyunu tanımak için yeniden giriş gerekiyor. " + e.Message);
            _access = null;
            rp.PresenceTokenProtected = "";
            _save();
            Status = "Sony oturumunun süresi doldu; yeniden bağlanın.";
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException)
        {
            Log.Error("PSN çevrimiçi durumu", e);
            Status = "PSN durumu okunamadı: " + e.Message;
            return null;
        }
    }
}
