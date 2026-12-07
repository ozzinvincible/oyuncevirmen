using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace OyunCevirmen.Core.RemotePlay;

/// <summary>
/// Sony'nin kendi giriş sayfasıyla (Remote Play uygulamasının kullandığı OAuth akışı) PSN hesap kimliğini alır.
/// Kullanıcı e-posta ve şifresini yalnız Sony'nin sayfasına yazar; uygulama yalnız dönen tek kullanımlık kodu
/// kimlik numarasına çevirir. Şifre ya da oturum anahtarı saklanmaz.
/// </summary>
public static class PsnAuth
{
    private const string ClientId = "ba495a24-818c-472b-b12d-ff231c1b5745";
    private const string ClientSecret = "mvaiZkRsAsI1IBkY"; // Remote Play uygulamasının herkese açık istemci sırrı
    public const string RedirectUri = "https://remoteplay.dl.playstation.net/remoteplay/redirect";
    private const string TokenUrl = "https://auth.api.sonyentertainmentnetwork.com/2.0/oauth/token";

    public static string LoginUrl(string locale = "tr_TR") =>
        "https://auth.api.sonyentertainmentnetwork.com/2.0/oauth/authorize" +
        $"?service_entity=urn:service-entity:psn&response_type=code&client_id={ClientId}" +
        $"&redirect_uri={Uri.EscapeDataString(RedirectUri)}&scope=psn:clientapp&request_locale={locale}" +
        "&ui=pr&service_logo=ps&layout_type=popup&smcid=remoteplay&prompt=always&PlatformPrivacyWs1=minimal";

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
        var q = new Uri(url).Query.TrimStart('?');
        foreach (var part in q.Split('&'))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2 && kv[0] == "code") return Uri.UnescapeDataString(kv[1]);
        }
        return null;
    }

    public sealed record Account(string OnlineId, byte[] AccountId)
    {
        public string AccountIdBase64 => Convert.ToBase64String(AccountId);
    }

    /// <summary>Kodu erişim anahtarına, onu da hesap kimliğine çevirir.</summary>
    public static async Task<Account> ExchangeAsync(HttpClient http, string code, CancellationToken ct = default)
    {
        var basic = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes($"{ClientId}:{ClientSecret}")));
        using var tokenReq = new HttpRequestMessage(HttpMethod.Post, TokenUrl)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = RedirectUri,
            }),
        };
        tokenReq.Headers.Authorization = basic;
        using var tokenRes = await http.SendAsync(tokenReq, ct);
        var tokenJson = await tokenRes.Content.ReadAsStringAsync(ct);
        if (!tokenRes.IsSuccessStatusCode) throw new RemotePlayException($"Sony girişi tamamlanamadı (HTTP {(int)tokenRes.StatusCode}). Yeniden deneyin.");
        string accessToken;
        using (var doc = JsonDocument.Parse(tokenJson))
            accessToken = doc.RootElement.GetProperty("access_token").GetString() ?? throw new RemotePlayException("Sony erişim anahtarı vermedi.");

        using var infoReq = new HttpRequestMessage(HttpMethod.Get, $"{TokenUrl}/{accessToken}");
        infoReq.Headers.Authorization = basic;
        using var infoRes = await http.SendAsync(infoReq, ct);
        var infoJson = await infoRes.Content.ReadAsStringAsync(ct);
        if (!infoRes.IsSuccessStatusCode) throw new RemotePlayException($"PSN hesap bilgisi alınamadı (HTTP {(int)infoRes.StatusCode}).");
        using var info = JsonDocument.Parse(infoJson);
        var root = info.RootElement;
        var userId = root.GetProperty("user_id");
        ulong id = userId.ValueKind == JsonValueKind.Number ? userId.GetUInt64() : ulong.Parse(userId.GetString()!);
        var online = root.TryGetProperty("online_id", out var o) ? o.GetString() ?? "" : "";
        return new Account(online, AccountIdBytes(id));
    }

    /// <summary>Remote Play'in beklediği biçim: kullanıcı numarası 8 bayt little-endian.</summary>
    public static byte[] AccountIdBytes(ulong userId) => BitConverter.IsLittleEndian
        ? BitConverter.GetBytes(userId)
        : BitConverter.GetBytes(userId).Reverse().ToArray();
}
