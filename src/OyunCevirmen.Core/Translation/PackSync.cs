using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OyunCevirmen.Core.Translation;

/// <summary>Yama deposundaki (katalog) bir yama.</summary>
public sealed record RemotePack(string Id, string Title, long Size, string Sha256, bool Pool)
{
    public string FileName => Id + ".json.gz";
}

/// <summary>Eşitleme sonucu yapılacaklar: indirilecek yamalar ve silinecek (eskiden bizim indirdiğimiz) yamalar.</summary>
public sealed record SyncPlan(IReadOnlyList<RemotePack> Download, IReadOnlyList<string> Delete);

/// <summary>
/// Hazır yama deposunun katalogunu okur ve bilgisayardaki yamalarla karşılaştırır. Ağ ve dosya işi yapmaz (App'teki
/// PackStore yapar); burada yalnız karar verilir.
/// </summary>
public static partial class PackSync
{
    public const int Format = 1;

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,80}$")]
    private static partial Regex SafeId();

    /// <summary>katalog.json: {"bicim":1,"yamalar":[{"id","baslik","boyut","sha256","havuz"}]}. Bozuksa boş liste.</summary>
    public static IReadOnlyList<RemotePack> ParseCatalog(string json)
    {
        var list = new List<RemotePack>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("bicim", out var f) || f.ValueKind != JsonValueKind.Number || f.GetInt32() > Format) return list;
            if (!root.TryGetProperty("yamalar", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
            var seen = new HashSet<string>();
            foreach (var p in arr.EnumerateArray())
            {
                var id = Str(p, "id");
                var sha = Str(p, "sha256").ToLowerInvariant();
                if (!SafeId().IsMatch(id) || sha.Length == 0 || !seen.Add(id)) continue;
                long size = p.TryGetProperty("boyut", out var b) && b.ValueKind == JsonValueKind.Number ? b.GetInt64() : 0;
                bool pool = p.TryGetProperty("havuz", out var h) && h.ValueKind == JsonValueKind.True;
                var title = Str(p, "baslik");
                list.Add(new RemotePack(id, title.Length > 0 ? title : id, size, sha, pool || id.StartsWith("pool-")));
            }
        }
        catch (JsonException) { list.Clear(); }
        return list;
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() ?? "" : "";

    /// <summary>
    /// Katalogla bilgisayardakini karşılaştırır. <paramref name="localSha"/>: klasördeki yamalar (kimlik → sha256).
    /// <paramref name="ownedIds"/>: daha önce depodan bizim indirdiğimiz yamalar. Kullanıcının kendi koyduğu dosyaya
    /// (ownedIds'de olmayan) hiç dokunulmaz.
    /// </summary>
    public static SyncPlan Plan(IReadOnlyList<RemotePack> remote, IReadOnlyDictionary<string, string> localSha, IReadOnlySet<string> ownedIds)
    {
        var download = new List<RemotePack>();
        foreach (var r in remote)
        {
            if (!localSha.TryGetValue(r.Id, out var sha)) { download.Add(r); continue; }
            if (!ownedIds.Contains(r.Id)) continue;
            if (!string.Equals(sha, r.Sha256, StringComparison.OrdinalIgnoreCase)) download.Add(r);
        }
        var remoteIds = remote.Select(r => r.Id).ToHashSet();
        var delete = ownedIds.Where(id => !remoteIds.Contains(id) && localSha.ContainsKey(id)).OrderBy(x => x).ToList();
        return new SyncPlan(download, delete);
    }

    public static string Sha256Of(Stream s) => Convert.ToHexStringLower(SHA256.HashData(s));
}
