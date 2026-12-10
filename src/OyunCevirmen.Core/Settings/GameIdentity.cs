using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using OyunCevirmen.Core.Translation;

namespace OyunCevirmen.Core.Settings;

/// <summary>
/// Oyunun resmî kaynaktan okunan kimliği: PC'de mağazanın kurulum kaydı (Steam, Epic, Xbox, GOG), PS5'te konsolun
/// ağ yanıtı. Topluluk havuzu yalnız böyle kesin tanınan oyunların satırlarını alır.
/// </summary>
public sealed record GameIdentity(string Id, string Title, string Source, string? StoreId)
{
    private static readonly Regex ServerId = new("^[a-z0-9][a-z0-9-]{0,80}$", RegexOptions.Compiled);
    private static readonly Regex EditionSuffix = new(@"\s*(?:[:\-–—]\s*|\(\s*)[^:\-–—()]*\bedition\s*\)?\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Mağaza adından sürüm ekini ve ™ ® © işaretlerini atar ("…: Definitive Edition" → "…").</summary>
    public static string CleanTitle(string? title)
    {
        var t = (title ?? "").Replace("™", "").Replace("®", "").Replace("©", "").Trim();
        var cut = EditionSuffix.Replace(t, "").Trim();
        return cut.Length >= 3 ? cut : t;
    }

    /// <summary>Addan havuz kimliği üretir ("Assassin's Creed® Black Flag Resynced" → "assassins-creed-black-flag-resynced").</summary>
    public static string? Slug(string? title)
    {
        var t = CleanTitle(title).Replace("'", "").Replace("’", "").Replace("ı", "i").Replace("İ", "i")
                                 .Replace("ß", "ss").Replace("æ", "ae").Replace("ø", "o").ToLowerInvariant();
        var sb = new StringBuilder();
        foreach (var ch in t.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch is >= 'a' and <= 'z' or >= '0' and <= '9' ? ch : '-');
        }
        var s = Regex.Replace(sb.ToString(), "-+", "-").Trim('-');
        if (s.Length > 80) s = s[..80].TrimEnd('-');
        return ServerId.IsMatch(s) ? s : null;
    }

    public static GameIdentity? Create(string? title, string source, string? storeId)
    {
        var name = CleanTitle(title);
        return Slug(name) is { } id ? new GameIdentity(id, name, source, storeId) : null;
    }

    /// <summary>PS5'in "running-app-titleid" / "running-app-name" yanıtından kimlik; ana ekran ve sistem uygulamaları oyun değildir.</summary>
    public static GameIdentity? FromPs5(string? titleId, string? name)
    {
        var tid = (titleId ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (!tid.StartsWith("PPSA", StringComparison.OrdinalIgnoreCase) && !tid.StartsWith("CUSA", StringComparison.OrdinalIgnoreCase)) return null;
        return Create(name, "ps5", tid.ToUpperInvariant());
    }

    /// <summary>PS5 profilinde elle yazılan oyun bu süre sonra unutulur (konsolda oyun değişebilir).</summary>
    public static readonly TimeSpan ManualConsoleLife = TimeSpan.FromHours(8);

    /// <summary>
    /// "Yeni oyun ekle" ile yazılan oyunun kimliği. PS5 profilinde yalnız girildikten sonraki 8 saat geçerlidir;
    /// bilgisayar oyununun profili tek oyuna aittir, orada süresi dolmaz.
    /// </summary>
    public static GameIdentity? Manual(string? title, DateTime? since, bool console, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(title)) return null;
        if (console && (since is null || now - since.Value > ManualConsoleLife)) return null;
        return Create(title, "elle", null);
    }

    /// <summary>
    /// Havuza gidecek satırın oyun kimliği. Depodan gelen bir yama yüklüyse ve tanınan oyunla çelişmiyorsa onun kimliği
    /// ("pool-" öneki atılır); yoksa tanınan oyunun kimliği; ikisi de yoksa null (satır gönderilmez).
    /// </summary>
    public static string? PoolGameId(string? packId, string? packTitle, bool packInRegistry, GameIdentity? identity)
    {
        if (!string.IsNullOrWhiteSpace(packId) && packInRegistry)
        {
            var baseId = packId.StartsWith("pool-", StringComparison.OrdinalIgnoreCase) ? packId[5..] : packId;
            if (identity is null || PackCatalog.SameGame(packTitle, baseId, identity.Title)) return baseId;
        }
        return identity?.Id;
    }
}

/// <summary>Oyun mağazalarının kurulum kayıtlarından, çalışan exe'nin hangi oyun olduğunu okur.</summary>
public static class StoreManifests
{
    public static string EpicManifestFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");

    private static readonly Regex VdfPair = new("\"([^\"]+)\"\\s+\"([^\"]*)\"", RegexOptions.Compiled);
    private const int MaxLevels = 6;

    /// <summary>Exe yolundan oyunun kimliği; hiçbir mağaza kaydı yoksa null.</summary>
    public static GameIdentity? Identify(string? exePath, string? epicManifestFolder = null)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return null;
        try
        {
            var full = Path.GetFullPath(exePath);
            return Steam(full) ?? Epic(full, epicManifestFolder ?? EpicManifestFolder) ?? Xbox(full) ?? Gog(full);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException or ArgumentException or NotSupportedException)
        {
            return null; // kayıt okunamıyorsa oyun kesin tanınmamış sayılır
        }
    }

    internal static GameIdentity? Steam(string exe)
    {
        var parts = exe.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        for (int i = 0; i + 2 < parts.Length; i++)
        {
            if (!parts[i].Equals("steamapps", StringComparison.OrdinalIgnoreCase) || !parts[i + 1].Equals("common", StringComparison.OrdinalIgnoreCase)) continue;
            var steamapps = string.Join(Path.DirectorySeparatorChar, parts[..(i + 1)]);
            if (steamapps.EndsWith(':')) steamapps += Path.DirectorySeparatorChar;
            var folder = parts[i + 2];
            if (!Directory.Exists(steamapps)) return null;
            foreach (var acf in Directory.EnumerateFiles(steamapps, "appmanifest_*.acf"))
            {
                var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (Match m in VdfPair.Matches(File.ReadAllText(acf)))
                    kv.TryAdd(m.Groups[1].Value, m.Groups[2].Value);
                if (kv.TryGetValue("installdir", out var dir) && dir.Equals(folder, StringComparison.OrdinalIgnoreCase))
                    return GameIdentity.Create(kv.GetValueOrDefault("name"), "steam", kv.GetValueOrDefault("appid"));
            }
            return null;
        }
        return null;
    }

    internal static GameIdentity? Epic(string exe, string manifests)
    {
        if (!Directory.Exists(manifests)) return null;
        foreach (var item in Directory.EnumerateFiles(manifests, "*.item"))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(item));
                var root = doc.RootElement;
                var loc = Str(root, "InstallLocation");
                if (string.IsNullOrWhiteSpace(loc)) continue;
                var dir = Path.GetFullPath(loc).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                if (!exe.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) continue;
                return GameIdentity.Create(Str(root, "DisplayName"), "epic", Str(root, "AppName"));
            }
            catch (JsonException) { }
        }
        return null;
    }

    internal static GameIdentity? Xbox(string exe)
    {
        foreach (var dir in Ancestors(exe))
        {
            var cfg = Path.Combine(dir, "MicrosoftGame.config");
            if (!File.Exists(cfg)) continue;
            var x = XDocument.Load(cfg);
            var name = x.Descendants().FirstOrDefault(e => e.Name.LocalName == "ShellVisuals")?.Attribute("DefaultDisplayName")?.Value;
            if (name is null || name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase)) return null;
            var id = x.Descendants().FirstOrDefault(e => e.Name.LocalName == "Identity")?.Attribute("Name")?.Value;
            return GameIdentity.Create(name, "xbox", id);
        }
        return null;
    }

    internal static GameIdentity? Gog(string exe)
    {
        foreach (var dir in Ancestors(exe))
        {
            foreach (var info in Directory.EnumerateFiles(dir, "goggame-*.info"))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(info));
                    if (GameIdentity.Create(Str(doc.RootElement, "name"), "gog", Str(doc.RootElement, "gameId")) is { } g) return g;
                }
                catch (JsonException) { }
            }
        }
        return null;
    }

    private static IEnumerable<string> Ancestors(string exe)
    {
        var dir = Path.GetDirectoryName(exe);
        for (int i = 0; i < MaxLevels && !string.IsNullOrEmpty(dir); i++)
        {
            if (Directory.Exists(dir)) yield return dir;
            var parent = Path.GetDirectoryName(dir);
            if (parent == dir) yield break;
            dir = parent;
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
