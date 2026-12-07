using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OyunCevirmen.Core.Text;

namespace OyunCevirmen.Core.Translation;

/// <summary>
/// Hazır çeviri paketleri (oyunun tüm replikleri önceden çevrilmiş). Ekranda okunan cümle pakette varsa
/// yapay zekâ beklenmeden anında gösterilir. Desteklenen biçimler:
///  - Oyun Çevirmen: {"format":"oyuncevirmen-1","title":"...","entries":{"English line":"Türkçe satır"}}
///  - Düz sözlük:    {"English line":"Türkçe satır", ...}
///  - GameTranslator paketleri (format 2, .json.gz): anahtar = SHA-256(sadeleştirilmiş İngilizce) ilk 16 hex.
///  - GameTranslator eski topluluk paketi: {"terms":[{"en":"...","tr":"..."}]}
/// </summary>
public sealed class PackLibrary
{
    private readonly object _lock = new();
    private Dictionary<string, string> _entries = new();
    private Dictionary<string, string> _segments = new();

    public string Title { get; private set; } = "";
    public string? LoadedPath { get; private set; }
    public int Count { get { lock (_lock) return _entries.Count + _segments.Count; } }

    public static string HashKey(string text)
    {
        var normalized = TextMatch.Normalize(text);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }

    public void Unload()
    {
        lock (_lock)
        {
            _entries = new();
            _segments = new();
            Title = "";
            LoadedPath = null;
            ExtraCount = 0;
        }
    }

    /// <summary>Dosyayı (ve varsa ek satır havuzlarını) yükler; ana dosya okunamazsa açıklayıcı hata fırlatır.</summary>
    public void Load(string path, IEnumerable<string>? extras = null)
    {
        var (entries, segments, title) = Parse(path);
        int extra = 0;
        foreach (var x in extras ?? Array.Empty<string>())
        {
            try
            {
                var (e2, s2, _) = Parse(x);
                foreach (var (k, v) in e2) if (entries.TryAdd(k, v)) extra++;
                foreach (var (k, v) in s2) segments.TryAdd(k, v);
            }
            catch { /* ek havuz bozuksa ana yama yine kullanılır */ }
        }
        lock (_lock)
        {
            _entries = entries;
            _segments = segments;
            Title = title;
            LoadedPath = path;
            ExtraCount = extra;
        }
    }

    /// <summary>Ek havuzlardan gelen satır sayısı.</summary>
    public int ExtraCount { get; private set; }

    private static (Dictionary<string, string> Entries, Dictionary<string, string> Segments, string Title) Parse(string path)
    {
        JsonNode? root;
        using (var stream = OpenMaybeGzip(path))
            root = JsonNode.Parse(stream);
        if (root is not JsonObject obj) throw new InvalidDataException("Paket bir JSON nesnesi değil.");

        var entries = new Dictionary<string, string>();
        var segments = new Dictionary<string, string>();
        string title = obj["title"]?.GetValue<string>() ?? obj["name"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(path.Replace(".json.gz", ""));

        var format = obj["format"];
        bool hashed = format is JsonValue v && v.TryGetValue<int>(out var f) && f >= 2;

        if (obj["entries"] is JsonObject e)
        {
            Fill(entries, e, hashed);
            if (obj["segments"] is JsonObject s) Fill(segments, s, hashed);
        }
        else if (obj["terms"] is JsonArray terms)
        {
            foreach (var t in terms.OfType<JsonObject>())
            {
                var en = t["en"]?.GetValue<string>();
                var tr = t["tr"]?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(en) && !string.IsNullOrWhiteSpace(tr)) entries[HashKey(en)] = tr;
            }
        }
        else
        {
            // Düz sözlük: bütün değerler dize olmalı.
            foreach (var (k, val) in obj)
                if (val is JsonValue sv && sv.TryGetValue<string>(out var tr) && !string.IsNullOrWhiteSpace(tr))
                    entries[HashKey(k)] = tr;
        }

        if (entries.Count == 0) throw new InvalidDataException("Pakette çeviri bulunamadı.");
        return (entries, segments, title);
    }

    private static void Fill(Dictionary<string, string> target, JsonObject source, bool hashed)
    {
        foreach (var (k, val) in source)
        {
            if (val is not JsonValue sv || !sv.TryGetValue<string>(out var tr) || string.IsNullOrWhiteSpace(tr)) continue;
            target[hashed ? k : HashKey(k)] = tr;
        }
    }

    private static Stream OpenMaybeGzip(string path)
    {
        var fs = File.OpenRead(path);
        int b1 = fs.ReadByte(), b2 = fs.ReadByte();
        fs.Position = 0;
        return b1 == 0x1f && b2 == 0x8b ? new GZipStream(fs, CompressionMode.Decompress) : fs;
    }

    /// <summary>Ekrandaki metnin paketteki çevirisi; yoksa null.</summary>
    public string? Lookup(string text)
    {
        Dictionary<string, string> entries, segments;
        lock (_lock)
        {
            entries = _entries;
            segments = _segments;
        }
        if (entries.Count == 0) return null;

        if (entries.TryGetValue(HashKey(text), out var whole)) return whole;

        var (speaker, body) = Speaker.Split(text);
        foreach (var candidate in new[] { body, OcrCleaner.CleanLine(body) })
        {
            if (candidate.Length == 0) continue;
            if (entries.TryGetValue(HashKey(candidate), out var tr)) return Speaker.Join(speaker, tr);
        }

        // Birden çok cümle: her biri pakette varsa birleştir.
        var sentences = Sentences.Split(body);
        if (sentences.Count > 1)
        {
            var parts = new List<string>();
            foreach (var s in sentences)
            {
                var k = HashKey(s);
                if (entries.TryGetValue(k, out var p) || segments.TryGetValue(k, out p)) parts.Add(p);
                else return null;
            }
            return Speaker.Join(speaker, string.Join(" ", parts));
        }
        if (segments.TryGetValue(HashKey(body), out var seg)) return Speaker.Join(speaker, seg);
        return null;
    }

    /// <summary>Kullanıcının kendi çevirilerinden Oyun Çevirmen paketi yazar.</summary>
    public static void Write(string path, string title, IEnumerable<KeyValuePair<string, string>> lines)
    {
        var entries = new JsonObject();
        foreach (var (en, tr) in lines) entries[en] = tr;
        var root = new JsonObject { ["format"] = "oyuncevirmen-1", ["title"] = title, ["entries"] = entries };
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
    }
}
