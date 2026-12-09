using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace OyunCevirmen.Core.Translation;

/// <summary>Bilgisayarda bulunan bir hazır yama dosyası.</summary>
public sealed record PackEntry(string Id, string Title, string Path, long SizeBytes, string Origin)
{
    /// <summary>"ek satırlar" havuzu mu (ana yamaya eklenir)?</summary>
    public bool IsPool => Id.StartsWith("pool-", StringComparison.OrdinalIgnoreCase);

    /// <summary>Havuzun ait olduğu oyunun adı ("Red Dead Redemption 2 (ek satırlar)" → "Red Dead Redemption 2").</summary>
    public string GameTitle => CleanTitle(Title);

    /// <summary>Yama başlığından "(ek satırlar)" gibi ekleri atar.</summary>
    public static string CleanTitle(string title) =>
        Regex.Replace(title ?? "", @"\s*\((ek satırlar|extra lines)\)\s*$", "", RegexOptions.IgnoreCase).Trim();

    public string SizeText => SizeBytes >= 1024 * 1024 ? $"{SizeBytes / 1024.0 / 1024.0:0.#} MB" : $"{Math.Max(1, SizeBytes / 1024)} KB";
}

/// <summary>
/// Bilgisayardaki hazır yama klasörlerini tarar ve algılanan oyuna uygun yamayı bulur.
/// Yamalar uygulamanın içine konmaz: kullanıcının kendi indirdiği/kurduğu dosyalar okunur.
/// </summary>
public static class PackCatalog
{
    /// <summary>Oyun programı adından yama kimliğine bilinen eşleşmeler (ürün adı okunamayan oyunlar için).</summary>
    private static readonly Dictionary<string, string> ProcessAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RDR2"] = "red-dead-redemption-2",
        ["eldenring"] = "elden-ring",
        ["GTA5"] = "gta-5",
        ["GTA5_Enhanced"] = "gta-5",
        ["ACShadows"] = "assassins-creed-shadows",
        ["ModernWarfare"] = "call-of-duty-modern-warfare-2019",
        ["DeathStranding"] = "death-stranding-directors-cut",
        ["ds"] = "death-stranding-directors-cut",
        ["MafiaTheOldCountry"] = "mafia-the-old-country",
        ["Spider-Man2"] = "marvels-spider-man-2",
    };

    /// <summary>Klasörlerdeki yamaları listeler (aynı kimlik iki yerdeyse ilk klasördeki kazanır).</summary>
    public static IReadOnlyList<PackEntry> Scan(IEnumerable<(string Folder, string Origin)> folders)
    {
        var list = new List<PackEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (folder, origin) in folders)
        {
            if (!Directory.Exists(folder)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(folder).Where(f => f.EndsWith(".json.gz", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).ToList(); }
            catch { continue; }
            foreach (var file in files)
            {
                var entry = ReadHeader(file, origin);
                if (entry is not null && seen.Add(entry.Id)) list.Add(entry);
            }
        }
        return list.OrderBy(p => p.IsPool).ThenBy(p => p.GameTitle, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Dosyanın yalnız başını açıp kimliğini ve adını okur (büyük yamalar tamamen açılmaz).</summary>
    public static PackEntry? ReadHeader(string path, string origin)
    {
        try
        {
            var size = new FileInfo(path).Length;
            string head;
            using (var fs = File.OpenRead(path))
            {
                int b1 = fs.ReadByte(), b2 = fs.ReadByte();
                fs.Position = 0;
                using Stream s = b1 == 0x1f && b2 == 0x8b ? new GZipStream(fs, CompressionMode.Decompress) : fs;
                var buf = new byte[16 * 1024];
                int n = 0, r;
                while (n < buf.Length && (r = s.Read(buf, n, buf.Length - n)) > 0) n += r;
                head = Encoding.UTF8.GetString(buf, 0, n);
            }
            var fileId = System.IO.Path.GetFileName(path);
            fileId = Regex.Replace(fileId, @"\.json(\.gz)?$", "", RegexOptions.IgnoreCase);
            // Başlık alanları "entries" sözlüğünden önce gelir; sözlüğün içine bakmamak için orada kes.
            var cut = head.IndexOf("\"entries\"", StringComparison.Ordinal);
            var meta = cut > 0 ? head[..cut] : head;
            var id = Field(meta, "id") ?? fileId;
            var title = Field(meta, "title") ?? Field(meta, "name") ?? Prettify(fileId);
            return new PackEntry(id, title, path, size, origin);
        }
        catch
        {
            return null;
        }
    }

    private static string? Field(string json, string name)
    {
        var m = Regex.Match(json, "\"" + name + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
        if (!m.Success) return null;
        try { return System.Text.Json.JsonSerializer.Deserialize<string>("\"" + m.Groups[1].Value + "\""); }
        catch { return m.Groups[1].Value; }
    }

    private static string Prettify(string id) =>
        string.Join(' ', id.Split('-', '_').Where(w => w.Length > 0).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

    /// <summary>Karşılaştırma için sade ad: küçük harf, yalnız harf ve rakam, "the" ve ™ gibi ekler atılır.</summary>
    public static string Simplify(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var t = s.ToLowerInvariant().Replace("’", "'");
        t = Regex.Replace(t, @"\b(the|marvel's|marvels)\b", " ");
        return Regex.Replace(t, @"[^a-z0-9]", "");
    }

    /// <summary>
    /// Profilde kayıtlı yama yolu: listede aynen varsa o; yoksa (yama başka klasöre taşındı, ör. eski GameTranslator
    /// klasöründen bizim klasöre) aynı dosya adlı yama; o da yoksa dosya hâlâ duruyorsa kendisi; yoksa null.
    /// </summary>
    public static string? ResolvePath(string? savedPath, IReadOnlyList<PackEntry> packs)
    {
        if (string.IsNullOrWhiteSpace(savedPath)) return null;
        var exact = packs.FirstOrDefault(p => string.Equals(p.Path, savedPath, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact.Path;
        var name = System.IO.Path.GetFileName(savedPath);
        var moved = packs.FirstOrDefault(p => string.Equals(System.IO.Path.GetFileName(p.Path), name, StringComparison.OrdinalIgnoreCase));
        if (moved is not null) return moved.Path;
        return File.Exists(savedPath) ? savedPath : null;
    }

    /// <summary>Algılanan oyuna uyan ana yama (havuzlar hariç); yoksa null.</summary>
    /// <param name="gameName">Ürün adı ya da profil adı (ör. "Red Dead Redemption 2").</param>
    /// <param name="process">Program adı (ör. "RDR2").</param>
    public static PackEntry? Match(IReadOnlyList<PackEntry> packs, string? gameName, string? process)
    {
        if (packs.Count == 0) return null;
        if (!string.IsNullOrWhiteSpace(process) && ProcessAliases.TryGetValue(process, out var aliasId))
        {
            var byAlias = packs.FirstOrDefault(p => p.Id.Equals(aliasId, StringComparison.OrdinalIgnoreCase))
                          ?? packs.FirstOrDefault(p => p.Id.Equals("pool-" + aliasId, StringComparison.OrdinalIgnoreCase));
            if (byAlias is not null) return byAlias;
        }
        var game = Simplify(gameName);
        if (game.Length < 4) return null;
        PackEntry? best = null;
        int bestScore = 0;
        foreach (var p in packs)
        {
            int score = Score(p.GameTitle, p.Id.Replace("pool-", ""), game);
            if (score > 0 && p.IsPool) score--;
            if (score > bestScore) { best = p; bestScore = score; }
        }
        return best;
    }

    /// <summary>Yama başlığı ve kimliği ile oyun adının ne kadar örtüştüğü (0 = başka oyun, 3 = aynı ad). game Simplify edilmiş olmalı.</summary>
    private static int Score(string packTitle, string packId, string game)
    {
        var title = Simplify(packTitle);
        var id = Simplify(packId);
        if (game.Length == 0) return 0;
        if (title == game || id == game) return 3;
        // "Elden Ring + Shadow of the Erdtree" ↔ "ELDEN RING", "Death Stranding 2: On the Beach" ↔ "Death Stranding 2"
        if (title.Length > game.Length && title.StartsWith(game) && !char.IsDigit(title[game.Length])) return 2;
        if (game.Length > title.Length && game.StartsWith(title) && title.Length >= 6 && !char.IsDigit(game[title.Length])) return 1;
        return 0;
    }

    /// <summary>Yama (başlık ya da kimlik) bu oyuna mı ait?</summary>
    public static bool SameGame(string? packTitle, string? packId, string? gameName)
    {
        var game = Simplify(gameName);
        return game.Length >= 4 && Score(PackEntry.CleanTitle(packTitle ?? ""), (packId ?? "").Replace("-", ""), game) > 0;
    }

    /// <summary>Ana yamayla birlikte yüklenecek "ek satırlar" havuzları.</summary>
    public static IReadOnlyList<PackEntry> PoolsFor(IReadOnlyList<PackEntry> packs, PackEntry main)
    {
        if (main.IsPool) return Array.Empty<PackEntry>();
        var title = Simplify(main.GameTitle);
        var id = main.Id;
        return packs.Where(p => p.IsPool && (Simplify(p.GameTitle) == title || p.Id.Equals("pool-" + id, StringComparison.OrdinalIgnoreCase))).ToList();
    }
}
