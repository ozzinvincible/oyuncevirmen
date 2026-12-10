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
    /// <summary>Okuma hatalarına dayanıklı anahtarla (bkz. <see cref="LooseKey"/>) aynı çeviriler; yalnız düz metin anahtarlı yamalarda.</summary>
    private Dictionary<string, string> _loose = new();
    /// <summary>Şifreli anahtarlı yamanın bozuk okumaya dayanıklı yakın satır dizini (yamada "fuzzy" bölümü varsa).</summary>
    private PackNearIndex? _near;

    /// <summary>Gevşek eşleşme için en az harf sayısı (kısa menü kelimeleri yanlış eşleşmesin).</summary>
    public const int LooseMinLength = 12;
    /// <summary>Bellek için: bundan uzun satırlar gevşek sözlüğe alınmaz.</summary>
    public const int LooseMaxLength = 160;

    /// <summary>
    /// Ekrandan okumada karışan karakterleri tek biçime indiren anahtar: küçük harf, rn→m, vv→w, 0→o, 1/i/|→l;
    /// harf ve rakam dışındaki her şey (noktalama, boşluk) silinir.
    /// </summary>
    public static string LooseKey(string text)
    {
        var t = text.ToLowerInvariant().Replace("rn", "m").Replace("vv", "w");
        var sb = new StringBuilder(t.Length);
        foreach (var ch in t)
        {
            char c = ch switch { '0' => 'o', '1' => 'l', 'i' => 'l', 'ı' => 'l', '|' => 'l', _ => ch };
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        }
        return sb.ToString();
    }

    private static readonly (string From, string To)[] OcrSwaps =
        [("rn", "m"), ("vv", "w"), ("0", "o"), ("1", "l"), ("1", "i"), ("l", "i"), ("i", "l"), ("ii", "ll"), ("cl", "d")];

    /// <summary>
    /// Okunan metnin (sadeleştirilmiş hali) ekrandan okumada sık karışan harflere göre olası düzeltmeleri: önce kendisi,
    /// sonra tek, sonra iki değişiklikli halleri; en çok <paramref name="max"/> tane. Şifreli anahtarlı yamalarda
    /// gevşek sözlük kurulamadığı için bu haller tek tek aranır.
    /// </summary>
    public static IEnumerable<string> OcrVariants(string text, int max = 64)
    {
        var n = TextMatch.Normalize(text);
        int count = 0;
        yield return n;
        if (++count >= max) yield break;
        var sites = new List<(int At, string From, string To)>();
        foreach (var (from, to) in OcrSwaps)
            for (int i = n.IndexOf(from, StringComparison.Ordinal); i >= 0; i = n.IndexOf(from, i + 1, StringComparison.Ordinal))
                sites.Add((i, from, to));
        sites.Sort((a, b) => a.At.CompareTo(b.At));
        var seen = new HashSet<string> { n };
        string Apply(params (int At, string From, string To)[] edits)
        {
            var sb = new StringBuilder(n);
            foreach (var e in edits.OrderByDescending(e => e.At))
                sb.Remove(e.At, e.From.Length).Insert(e.At, e.To);
            return sb.ToString();
        }
        foreach (var a in sites)
        {
            var v = Apply(a);
            if (!seen.Add(v)) continue;
            yield return v;
            if (++count >= max) yield break;
        }
        for (int x = 0; x < sites.Count; x++)
            for (int y = x + 1; y < sites.Count; y++)
            {
                var a = sites[x];
                var b = sites[y];
                if (b.At < a.At + a.From.Length) continue; // çakışan değişiklikler
                var v = Apply(a, b);
                if (!seen.Add(v)) continue;
                yield return v;
                if (++count >= max) yield break;
            }
    }

    /// <summary>
    /// İngilizce metinde olmayan işaretli harfleri sadeleştirir: yayın görüntüsünü okuyan OCR "a"yı "å", "e"yi "é" sanıyor
    /// ("their locatíons" → "their locations"). İşaretli harf yoksa metni olduğu gibi döndürür.
    /// </summary>
    public static string FoldAccents(string text)
    {
        if (text.All(c => c < 0x80)) return text;
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text.Normalize(NormalizationForm.FormD))
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch switch { 'æ' => "ae", 'Æ' => "Ae", 'ø' => "o", 'Ø' => "O", 'ß' => "ss", 'ı' => "i", _ => ch.ToString() });
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static void AddLoose(Dictionary<string, string> loose, string en, string tr)
    {
        if (en.Length > LooseMaxLength) return;
        var k = LooseKey(en);
        if (k.Length >= LooseMinLength) loose.TryAdd(k, tr);
    }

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
            _loose = new();
            _near = null;
            Title = "";
            LoadedPath = null;
            ExtraCount = 0;
        }
    }

    /// <summary>Dosyayı (ve varsa ek satır havuzlarını) yükler; ana dosya okunamazsa açıklayıcı hata fırlatır.</summary>
    public void Load(string path, IEnumerable<string>? extras = null)
    {
        var (entries, segments, title, loose, near) = Parse(path);
        int extra = 0;
        foreach (var x in extras ?? Array.Empty<string>())
        {
            try
            {
                var (e2, s2, _, l2, _) = Parse(x);
                foreach (var (k, v) in e2) if (entries.TryAdd(k, v)) extra++;
                foreach (var (k, v) in l2) loose.TryAdd(k, v);
                foreach (var (k, v) in s2) segments.TryAdd(k, v);
            }
            catch { /* ek havuz bozuksa ana yama yine kullanılır */ }
        }
        lock (_lock)
        {
            _entries = entries;
            _segments = segments;
            _loose = loose;
            _near = near;
            Title = title;
            LoadedPath = path;
            ExtraCount = extra;
        }
    }

    /// <summary>Ek havuzlardan gelen satır sayısı.</summary>
    public int ExtraCount { get; private set; }

    private static (Dictionary<string, string> Entries, Dictionary<string, string> Segments, string Title, Dictionary<string, string> Loose, PackNearIndex? Near) Parse(string path)
    {
        JsonNode? root;
        using (var stream = OpenMaybeGzip(path))
            root = JsonNode.Parse(stream);
        if (root is not JsonObject obj) throw new InvalidDataException("Paket bir JSON nesnesi değil.");

        var entries = new Dictionary<string, string>();
        var segments = new Dictionary<string, string>();
        var loose = new Dictionary<string, string>();
        string title = obj["title"]?.GetValue<string>() ?? obj["name"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(path.Replace(".json.gz", ""));

        var format = obj["format"];
        bool hashed = format is JsonValue v && v.TryGetValue<int>(out var f) && f >= 2;

        if (obj["entries"] is JsonObject e)
        {
            Fill(entries, e, hashed, loose);
            if (obj["segments"] is JsonObject s) Fill(segments, s, hashed);
        }
        else if (obj["terms"] is JsonArray terms)
        {
            foreach (var t in terms.OfType<JsonObject>())
            {
                var en = t["en"]?.GetValue<string>();
                var tr = t["tr"]?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(en) && !string.IsNullOrWhiteSpace(tr))
                {
                    entries[HashKey(en)] = tr;
                    AddLoose(loose, en, tr);
                }
            }
        }
        else
        {
            // Düz sözlük: bütün değerler dize olmalı.
            foreach (var (k, val) in obj)
                if (val is JsonValue sv && sv.TryGetValue<string>(out var tr) && !string.IsNullOrWhiteSpace(tr))
                {
                    entries[HashKey(k)] = tr;
                    AddLoose(loose, k, tr);
                }
        }

        if (entries.Count == 0) throw new InvalidDataException("Pakette çeviri bulunamadı.");
        // Yakın satır dizini anahtarların (satırlar + parçalar) tamamı üzerinden kurulmuştur.
        var near = hashed && obj["fuzzy"] is JsonObject fz
            ? PackNearIndex.Decode(fz, entries.Keys.Concat(segments.Keys).Distinct().ToList())
            : null;
        return (entries, segments, title, loose, near);
    }

    private static void Fill(Dictionary<string, string> target, JsonObject source, bool hashed, Dictionary<string, string>? loose = null)
    {
        foreach (var (k, val) in source)
        {
            if (val is not JsonValue sv || !sv.TryGetValue<string>(out var tr) || string.IsNullOrWhiteSpace(tr)) continue;
            target[hashed ? k : HashKey(k)] = tr;
            if (!hashed && loose is not null) AddLoose(loose, k, tr);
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
        Dictionary<string, string> entries, segments, loose;
        PackNearIndex? near;
        lock (_lock)
        {
            entries = _entries;
            segments = _segments;
            loose = _loose;
            near = _near;
        }
        if (entries.Count == 0) return null;

        if (entries.TryGetValue(HashKey(text), out var whole)) return whole;

        var (speaker, body) = Speaker.Split(text);
        foreach (var candidate in new[] { body, OcrCleaner.CleanLine(body), FoldAccents(body) })
        {
            if (candidate.Length == 0) continue;
            if (entries.TryGetValue(HashKey(candidate), out var tr)) return Speaker.Join(speaker, tr);
        }

        // Okuma hatası (l/I, rn/m, 0/O…): metnin olası düzeltilmiş halleri (şifreli anahtarlı yamalarda da çalışır).
        if (body.Length >= LooseMinLength)
            foreach (var variant in OcrVariants(body).Skip(1))
                if (entries.TryGetValue(HashKey(variant), out var fixedTr)) return Speaker.Join(speaker, fixedTr);

        // Okuma hatası, düz metin anahtarlı yamada: gevşek anahtarla (noktalama, boşluk farkları dahil).
        if (loose.Count > 0)
        {
            var lk = LooseKey(body);
            if (lk.Length >= LooseMinLength && loose.TryGetValue(lk, out var looseTr)) return Speaker.Join(speaker, looseTr);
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
                else if (LooseKey(s) is { Length: >= LooseMinLength } sk && loose.TryGetValue(sk, out p)) parts.Add(p);
                else return null;
            }
            return Speaker.Join(speaker, string.Join(" ", parts));
        }
        if (segments.TryGetValue(HashKey(body), out var seg)) return Speaker.Join(speaker, seg);

        // Son çare: bozuk okumanın yamadaki en yakın satırı (harf üçlüsü izleriyle; yalnız emin olunca).
        if (near?.Nearest(body) is { } key && (entries.TryGetValue(key, out var close) || segments.TryGetValue(key, out close)))
            return Speaker.Join(speaker, close);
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
