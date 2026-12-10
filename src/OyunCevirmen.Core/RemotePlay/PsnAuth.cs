using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace OyunCevirmen.Core.RemotePlay;

/// <summary>
/// Sony'nin kendi giriş sayfasıyla PSN hesabına bağlanır. Akış PlayStation App'in OAuth istemcisidir (açık kaynak PSN
/// araçlarının da kullandığı): Remote Play'in istemcisi PS5 eşleştirmesine yetiyor ama çevrimiçi durumu okumaya izin
/// vermiyor (HTTP 403), bu istemci ikisini de karşılar, böylece kullanıcı tek kez giriş yapar. Kullanıcı e-posta ve
/// şifresini yalnız Sony'nin sayfasına yazar; uygulama dönen tek kullanımlık kodu anahtara çevirir. Şifre hiç görülmez;
/// yenileme anahtarı yalnız "PS5'te açık oyunu tanı" için bu bilgisayarda şifreli saklanır.
/// </summary>
public static class PsnAuth
{
    private const string ClientId = "09515159-7237-4370-9b40-3806e67c0891";
    private const string ClientSecret = "ucPjka5tntB2KqsP"; // PlayStation App'in herkese açık istemci sırrı
    private const string Scope = "psn:mobile.v2.core psn:clientapp";
    public const string RedirectUri = "com.scee.psxandroid.scecompcall://redirect";
    private const string AuthBase = "https://ca.account.sony.com/api/authz/v3/oauth/";
    private const string TokenUrl = AuthBase + "token";
    /// <summary>Bu istemciyle alınmış anahtarların sürümü; eski (Remote Play istemcili) anahtarlar yeniden giriş ister.</summary>
    public const int ClientVersion = 2;

    public static string LoginUrl(string locale = "tr_TR") =>
        AuthBase + "authorize?access_type=offline&response_type=code" +
        $"&client_id={ClientId}&redirect_uri={Uri.EscapeDataString(RedirectUri)}&scope={Uri.EscapeDataString(Scope)}" +
        $"&service_entity=urn:service-entity:psn&ui=pr&request_locale={locale}";

    private static readonly string[] SonyDomains = ["sony.com", "sonyentertainmentnetwork.com", "playstation.com", "playstation.net"];

    /// <summary>Adres Sony'nin kendi alan adlarından birinde ve HTTPS ise true (giriş penceresindeki "gerçek Sony sayfası" işareti).</summary>
    public static bool IsSonyPage(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return false;
        var host = u.IdnHost.ToLowerInvariant();
        return SonyDomains.Any(d => host == d || host.EndsWith("." + d, StringComparison.Ordinal));
    }

    /// <summary>Yönlendirme adresinden ?code= değerini çıkarır; adres yönlendirme değilse null.</summary>
    public static string? CodeFromRedirect(string url)
    {
        if (!url.StartsWith(RedirectUri, StringComparison.OrdinalIgnoreCase)) return null;
        var qi = url.IndexOf('?');
        var q = qi < 0 ? "" : url[(qi + 1)..].Split('#')[0];
        foreach (var part in q.Split('&'))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2 && kv[0] == "code") return Uri.UnescapeDataString(kv[1]);
        }
        return null;
    }

    /// <param name="UserId">Hesap numarası (onluk sayı, PSN API'lerindeki accountId).</param>
    /// <param name="RefreshToken">Erişim anahtarını yenilemek için (çevrimiçi durumu okumada kullanılır).</param>
    public sealed record Account(string OnlineId, byte[] AccountId, string UserId = "", string? RefreshToken = null)
    {
        public string AccountIdBase64 => Convert.ToBase64String(AccountId);
    }

    private static AuthenticationHeaderValue Basic =>
        new("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes($"{ClientId}:{ClientSecret}")));

    /// <summary>Kodu anahtara, onu da hesap kimliğine çevirir.</summary>
    public static async Task<Account> ExchangeAsync(HttpClient http, string code, CancellationToken ct = default)
    {
        var (accessToken, refreshToken) = await TokenAsync(http, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = RedirectUri,
            ["token_format"] = "jwt",
        }, ct, expiredOn400: false);

        ulong id;
        using (var me = await GetJsonAsync(http, accessToken, "https://dms.api.playstation.com/api/v1/devices/accounts/me", ct))
        {
            var a = me.RootElement.GetProperty("accountId");
            id = a.ValueKind == JsonValueKind.Number ? a.GetUInt64() : ulong.Parse(a.GetString()!, CultureInfo.InvariantCulture);
        }
        var userId = id.ToString(CultureInfo.InvariantCulture);
        var online = "";
        try
        {
            using var prof = await GetJsonAsync(http, accessToken, $"https://m.np.playstation.com/api/userProfile/v1/internal/users/{userId}/profiles", ct);
            online = prof.RootElement.TryGetProperty("onlineId", out var o) ? o.GetString() ?? "" : "";
        }
        catch (RemotePlayException) { } // ad yalnız gösterim için
        return new Account(online, AccountIdBytes(id), userId, refreshToken);
    }

    /// <summary>Yenileme anahtarıyla yeni erişim anahtarı alır; Sony yeni yenileme anahtarı verirse o da döner.</summary>
    /// <exception cref="PsnSessionExpiredException">Yenileme anahtarı geçersiz (yeniden giriş gerekir).</exception>
    public static Task<(string Access, string? Refresh)> RefreshAsync(HttpClient http, string refreshToken, CancellationToken ct = default) =>
        TokenAsync(http, new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["scope"] = Scope,
            ["token_format"] = "jwt",
        }, ct, expiredOn400: true);

    private static async Task<(string Access, string? Refresh)> TokenAsync(HttpClient http, Dictionary<string, string> form, CancellationToken ct, bool expiredOn400)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, TokenUrl) { Content = new FormUrlEncodedContent(form) };
        req.Headers.Authorization = Basic;
        using var res = await http.SendAsync(req, ct);
        var json = await res.Content.ReadAsStringAsync(ct);
        if (expiredOn400 && (int)res.StatusCode is 400 or 401) throw new PsnSessionExpiredException("Sony oturumunun süresi doldu; yeniden giriş yapın.");
        if (!res.IsSuccessStatusCode)
        {
            if (expiredOn400) throw new HttpRequestException($"Sony oturumu yenilenemedi (HTTP {(int)res.StatusCode}).");
            throw new RemotePlayException($"Sony girişi tamamlanamadı (HTTP {(int)res.StatusCode}). Yeniden deneyin.");
        }
        using var doc = JsonDocument.Parse(json);
        var access = doc.RootElement.GetProperty("access_token").GetString() ?? throw new RemotePlayException("Sony erişim anahtarı vermedi.");
        var refresh = doc.RootElement.TryGetProperty("refresh_token", out var r) ? r.GetString() : null;
        return (access, refresh);
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient http, string accessToken, string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var res = await http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode) throw new RemotePlayException($"PSN hesap bilgisi alınamadı (HTTP {(int)res.StatusCode}).");
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
    }

    /// <summary>Remote Play'in beklediği biçim: kullanıcı numarası 8 bayt little-endian.</summary>
    public static byte[] AccountIdBytes(ulong userId) => BitConverter.IsLittleEndian
        ? BitConverter.GetBytes(userId)
        : BitConverter.GetBytes(userId).Reverse().ToArray();
}
