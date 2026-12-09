using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using OyunCevirmen.Core.Text;

namespace OyunCevirmen.Core.Translation;

/// <summary>
/// Bilgisayardaki bütün hazır yamaların satır özetleri (yalnız anahtarlar, çeviriler değil). Ekranda okunan bir cümlenin
/// hangi oyunun yamasında bulunduğunu söyler; oyun programı tanınamasa da (PS5, Remote Play, Parsec) oyunu altyazıdan
/// bulmaya yarar. Bir yamanın anahtarları ilk seferde dosyadan okunur ve diske küçük bir dizin olarak yazılır.
/// </summary>
public sealed class PackIndex
{
    private readonly List<(PackEntry Pack, ulong[] Keys)> _packs;

    public PackIndex(IEnumerable<(PackEntry Pack, ulong[] Keys)> packs)
    {
        _packs = packs.Select(p =>
        {
            var keys = p.Keys.ToArray();
            Array.Sort(keys);
            return (p.Pack, keys);
        }).ToList();
    }

    public int PackCount => _packs.Count;
    public long KeyCount => _packs.Sum(p => (long)p.Keys.Length);

    /// <summary>Yamalardan dizin kurar; "ek satır" havuzları oyun tanımada kullanılmaz.</summary>
    public static PackIndex Build(IEnumerable<PackEntry> packs, string cacheFolder, Action<string, Exception>? onError = null)
    {
        var list = new List<(PackEntry, ulong[])>();
        foreach (var p in packs.Where(p => !p.IsPool))
        {
            try { list.Add((p, LoadKeys(p.Path, cacheFolder))); }
            catch (Exception e) { onError?.Invoke(p.Path, e); }
        }
        return new PackIndex(list);
    }

    /// <summary>Metnin (ya da konuşmacısız gövdesinin, ya da cümlelerinden birinin) bulunduğu yamalar.</summary>
    public IReadOnlyList<PackEntry> Find(string text)
    {
        var keys = Candidates(text).ToList();
        if (keys.Count == 0) return Array.Empty<PackEntry>();
        var hits = new List<PackEntry>();
        foreach (var (pack, packKeys) in _packs)
            if (keys.Any(k => Array.BinarySearch(packKeys, k) >= 0)) hits.Add(pack);
        return hits;
    }

    /// <summary>
    /// Oyunu tanımak için aranacak özetler. Kısa yazılar ("Okay.", "Map") birçok oyunda geçtiğinden ayırt edici değildir:
    /// yalnız en az dört sözcüklü metin ve en az üç sözcüklü cümleler aranır.
    /// </summary>
    public static IEnumerable<ulong> Candidates(string text)
    {
        var (_, body) = Speaker.Split(text);
        if (Words(body) < 4) yield break;
        var seen = new HashSet<ulong>();
        foreach (var t in new[] { text, body })
            if (seen.Add(Key(t))) yield return Key(t);
        foreach (var s in Sentences.Split(body))
            if (Words(s) >= 3 && seen.Add(Key(s))) yield return Key(s);
    }

    private static int Words(string text) => TextMatch.Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    public static ulong Key(string text) => ulong.Parse(PackLibrary.HashKey(text), NumberStyles.HexNumber);

    /// <summary>Yamanın anahtarları: önce diskteki dizinden (dosya değişmediyse), yoksa yamayı okuyup dizini yazar.</summary>
    public static ulong[] LoadKeys(string path, string cacheFolder)
    {
        var info = new FileInfo(path);
        var name = $"{Path.GetFileName(path)}-{info.Length}-{info.LastWriteTimeUtc.Ticks}.idx";
        var cache = Path.Combine(cacheFolder, name);
        if (File.Exists(cache))
        {
            try
            {
                var bytes = File.ReadAllBytes(cache);
                if (bytes.Length % 8 == 0)
                {
                    var keys = new ulong[bytes.Length / 8];
                    Buffer.BlockCopy(bytes, 0, keys, 0, bytes.Length);
                    return keys;
                }
            }
            catch (IOException) { }
        }
        var read = ReadKeys(path);
        try
        {
            Directory.CreateDirectory(cacheFolder);
            // Aynı yamanın eski dizinleri silinir.
            foreach (var old in Directory.EnumerateFiles(cacheFolder, Path.GetFileName(path) + "-*.idx")) File.Delete(old);
            var bytes = new byte[read.Length * 8];
            Buffer.BlockCopy(read, 0, bytes, 0, bytes.Length);
            File.WriteAllBytes(cache, bytes);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return read;
    }

    /// <summary>Yama dosyasındaki bütün satırların özetleri (çeviriler belleğe alınmaz).</summary>
    public static ulong[] ReadKeys(string path)
    {
        using var fs = File.OpenRead(path);
        int b1 = fs.ReadByte(), b2 = fs.ReadByte();
        fs.Position = 0;
        using Stream s = b1 == 0x1f && b2 == 0x8b ? new GZipStream(fs, CompressionMode.Decompress) : fs;
        using var doc = JsonDocument.Parse(s);
        var root = doc.RootElement;
        bool hashed = root.TryGetProperty("format", out var f) && f.ValueKind == JsonValueKind.Number && f.GetInt32() >= 2;
        var keys = new List<ulong>();
        void Add(string k)
        {
            if (hashed && k.Length == 16 && ulong.TryParse(k, NumberStyles.HexNumber, null, out var v)) keys.Add(v);
            else if (!hashed) keys.Add(Key(k));
        }
        if (root.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in entries.EnumerateObject()) Add(p.Name);
            if (root.TryGetProperty("segments", out var segs) && segs.ValueKind == JsonValueKind.Object)
                foreach (var p in segs.EnumerateObject()) Add(p.Name);
        }
        else if (root.TryGetProperty("terms", out var terms) && terms.ValueKind == JsonValueKind.Array)
        {
            foreach (var t in terms.EnumerateArray())
                if (t.TryGetProperty("en", out var en) && en.GetString() is { Length: > 0 } e) keys.Add(Key(e));
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in root.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String) keys.Add(Key(p.Name));
        }
        return keys.ToArray();
    }
}

/// <summary>
/// Okunan altyazılardan hangi oyunun oynandığını çıkarır. Son on beş farklı uzun satırda bir yama en az üç kez
/// bulunmuşsa ve ikinci yamanın en az üç katı isabet aldıysa o oyun tanınmış sayılır. Yüklü yama hâlâ tutuyorsa
/// değiştirilmez; başka oyuna geçildiğinde yüklü yama tutmamaya başlar ve yenisine geçilir.
/// </summary>
public sealed class PackDetector
{
    public const int Window = 15;
    public const int MinHits = 3;

    private readonly object _lock = new();
    private readonly Queue<(string Text, PackEntry[] Packs)> _recent = new();

    /// <summary>
    /// Yeni okunan metin ve bulunduğu yamalar. Geçilmesi gereken yama varsa onu döndürür (yoksa null).
    /// </summary>
    /// <param name="currentPath">Şu anki profile bağlı yama dosyası (yoksa null).</param>
    public PackEntry? Feed(string text, IReadOnlyList<PackEntry> hits, string? currentPath)
    {
        var norm = TextMatch.Normalize(text);
        if (norm.Length == 0) return null;
        lock (_lock)
        {
            // Aynı altyazı her karede yeniden okunur: bir kez sayılır.
            if (_recent.Any(r => r.Text == norm)) return null;
            _recent.Enqueue((norm, hits.ToArray()));
            while (_recent.Count > Window) _recent.Dequeue();

            var counts = _recent.SelectMany(r => r.Packs)
                .GroupBy(p => p.Path, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Path: g.Key, Count: g.Count(), Pack: g.First()))
                .OrderByDescending(x => x.Count)
                .ToList();
            if (counts.Count == 0) return null;
            var best = counts[0];
            int second = counts.Count > 1 ? counts[1].Count : 0;
            if (best.Count < MinHits || best.Count < second * 3) return null;
            if (string.Equals(best.Path, currentPath, StringComparison.OrdinalIgnoreCase)) return null;
            int currentHits = counts.FirstOrDefault(c => string.Equals(c.Path, currentPath, StringComparison.OrdinalIgnoreCase)).Count;
            if (currentHits > 0 && best.Count < currentHits * 3) return null;
            // Geçiş yapıldı: eski pencere yeni kararı etkilemesin.
            _recent.Clear();
            return best.Pack;
        }
    }

    public void Reset()
    {
        lock (_lock) _recent.Clear();
    }
}
