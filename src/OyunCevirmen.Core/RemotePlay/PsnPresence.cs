using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.Core.RemotePlay;

/// <summary>Bir PSN hesabının o an oynadığı oyun (çevrimiçi durumundan).</summary>
public sealed record PsnPlaying(string AccountId, string TitleId, string TitleName, string Platform);

/// <summary>Sony oturumu geçersiz (yeniden giriş gerekir).</summary>
public sealed class PsnSessionExpiredException(string message) : Exception(message);

/// <summary>
/// PSN çevrimiçi durumundan PS5'te açık oyunu okur. PS5'in ağ yanıtı oyun adını vermediği için kullanılır.
/// Giriş yapılan hesap kendisi oynuyorsa onun, değilse arkadaş listesinde PS5'te oyun oynayan hesabın oyunu alınır
/// (ana hesabın çevrimiçi durumu arkadaşlara açık olmalıdır).
/// </summary>
public static class PsnPresence
{
    private const string Api = "https://m.np.playstation.com/api/userProfile/v1/internal/users/";

    /// <summary>Kendi ve arkadaşların durumunu okur, PS5'te oyun oynayanları döndürür.</summary>
    public static async Task<IReadOnlyList<PsnPlaying>> PlayingAsync(HttpClient http, string accessToken, string selfAccountId, CancellationToken ct = default)
    {
        var ids = new List<string> { selfAccountId };
        try
        {
            using var doc = await GetAsync(http, accessToken, Api + "me/friends?limit=100", ct);
            if (doc.RootElement.TryGetProperty("friends", out var friends) && friends.ValueKind == JsonValueKind.Array)
                ids.AddRange(friends.EnumerateArray().Select(f => f.ValueKind == JsonValueKind.String ? f.GetString() : f.ToString()).OfType<string>());
        }
        catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound) { } // arkadaş listesi gizli: yalnız kendisi
        var result = new List<PsnPlaying>();
        foreach (var chunk in ids.Distinct().Where(i => i.Length > 0).Chunk(100))
        {
            using var doc = await GetAsync(http, accessToken, Api + "basicPresences?type=primary&accountIds=" + string.Join(',', chunk), ct);
            result.AddRange(Parse(doc.RootElement));
        }
        return result;
    }

    private static async Task<JsonDocument> GetAsync(HttpClient http, string accessToken, string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var res = await http.SendAsync(req, ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized) throw new PsnSessionExpiredException("Sony oturumu geçersiz.");
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"PSN durumu okunamadı (HTTP {(int)res.StatusCode}).", null, res.StatusCode);
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
    }

    /// <summary>"basicPresences" yanıtından PS5'te oyun oynayan hesaplar.</summary>
    public static IReadOnlyList<PsnPlaying> Parse(JsonElement root)
    {
        var list = new List<PsnPlaying>();
        IEnumerable<JsonElement> items = root.TryGetProperty("basicPresences", out var arr) && arr.ValueKind == JsonValueKind.Array ? arr.EnumerateArray()
            : root.TryGetProperty("basicPresence", out var one) ? [one] : [];
        foreach (var p in items)
        {
            var id = Str(p, "accountId") ?? "";
            if (!p.TryGetProperty("gameTitleInfoList", out var games) || games.ValueKind != JsonValueKind.Array) continue;
            foreach (var g in games.EnumerateArray())
            {
                var tid = Str(g, "npTitleId") ?? Str(g, "titleId") ?? "";
                var name = Str(g, "titleName") ?? "";
                var platform = (Str(g, "launchPlatform") ?? Str(g, "format") ?? "").ToUpperInvariant();
                if (name.Length == 0 || platform != "PS5") continue;
                list.Add(new PsnPlaying(id, tid, name, platform));
                break;
            }
        }
        return list;
    }

    /// <summary>
    /// Hangi hesabın oyunu alınır: önce kendisi, sonra daha önce seçilen hesap, sonra PS5'te oynayan tek arkadaş.
    /// Birden fazla arkadaş farklı oyun oynuyorsa hangisi olduğu bilinemez: null.
    /// </summary>
    public static PsnPlaying? Choose(IReadOnlyList<PsnPlaying> playing, string selfAccountId, string? preferredAccountId)
    {
        if (playing.FirstOrDefault(p => p.AccountId == selfAccountId) is { } self) return self;
        if (preferredAccountId is { Length: > 0 } && playing.FirstOrDefault(p => p.AccountId == preferredAccountId) is { } pref) return pref;
        var others = playing.Where(p => p.AccountId != selfAccountId).ToList();
        return others.Select(p => p.TitleName).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1 ? others[0] : null;
    }

    /// <summary>PSN oyun kimliği ("PPSA01234_00") ve adından oyun kimliği.</summary>
    public static GameIdentity? Identity(PsnPlaying p) => GameIdentity.Create(p.TitleName, "psn", p.TitleId.Length > 0 ? p.TitleId.ToUpperInvariant() : null);

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            _ => null,
        } : null;
}
