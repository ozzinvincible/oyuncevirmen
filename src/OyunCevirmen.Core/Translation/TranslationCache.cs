using System.Text.Json;
using System.Text.Json.Serialization;
using OyunCevirmen.Core.Text;

namespace OyunCevirmen.Core.Translation;

/// <summary>
/// Kalıcı çeviri önbelleği. Aynı cümle ikinci kez görünürse çevirmene gidilmez. Kalite: 0 = hızlı motor,
/// 1 = kaliteli motor (Gemini vb.). Profil başına ayrı dosya (oyunun bağlamı çeviriyi değiştirir).
/// </summary>
public sealed class TranslationCache : IDisposable
{
    private sealed record Line([property: JsonPropertyName("k")] string Key,
                               [property: JsonPropertyName("t")] string Text,
                               [property: JsonPropertyName("q")] int Quality);

    private readonly string _directory;
    private readonly object _lock = new();
    private readonly Dictionary<string, Dictionary<string, (string Text, int Quality)>> _profiles = new();
    private readonly Dictionary<string, StreamWriter> _writers = new();
    private readonly bool _persist;

    public TranslationCache(string? directory = null, bool persist = true)
    {
        _directory = directory ?? Path.Combine(Settings.SettingsStore.DataDirectory, "onbellek");
        _persist = persist;
    }

    public static string Key(string source, string targetLanguage) => targetLanguage + "|" + TextMatch.Normalize(source);

    public bool TryGet(string profileId, string source, string targetLanguage, out string text, out int quality)
    {
        lock (_lock)
        {
            var table = Table(profileId);
            if (table.TryGetValue(Key(source, targetLanguage), out var e))
            {
                text = e.Text;
                quality = e.Quality;
                return true;
            }
        }
        text = "";
        quality = -1;
        return false;
    }

    public void Put(string profileId, string source, string targetLanguage, string text, int quality)
    {
        if (string.IsNullOrWhiteSpace(text) || TextMatch.Normalize(source).Length == 0) return;
        var key = Key(source, targetLanguage);
        lock (_lock)
        {
            var table = Table(profileId);
            if (table.TryGetValue(key, out var old) && old.Quality > quality) return;
            table[key] = (text, quality);
            if (!_persist) return;
            try
            {
                Writer(profileId).WriteLine(JsonSerializer.Serialize(new Line(key, text, quality)));
            }
            catch (IOException)
            {
                // Önbellek yazılamazsa çeviri yine çalışır.
            }
        }
    }

    public int Count(string profileId)
    {
        lock (_lock) return Table(profileId).Count;
    }

    /// <summary>Profilin önbelleğindeki çiftler (anahtar: normalleştirilmiş İngilizce metin). Paket dışa aktarmak için.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Entries(string profileId, string targetLanguage)
    {
        var prefix = targetLanguage + "|";
        lock (_lock)
            return Table(profileId)
                .Where(e => e.Key.StartsWith(prefix, StringComparison.Ordinal))
                .Select(e => new KeyValuePair<string, string>(e.Key[prefix.Length..], e.Value.Text))
                .ToList();
    }

    public void Clear(string profileId)
    {
        lock (_lock)
        {
            Table(profileId).Clear();
            if (_writers.Remove(profileId, out var w)) w.Dispose();
            try { File.Delete(PathFor(profileId)); } catch (IOException) { }
        }
    }

    private string PathFor(string profileId)
    {
        var safe = string.Concat(profileId.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_'));
        return Path.Combine(_directory, (safe.Length == 0 ? "genel" : safe) + ".jsonl");
    }

    private Dictionary<string, (string Text, int Quality)> Table(string profileId)
    {
        if (_profiles.TryGetValue(profileId, out var t)) return t;
        t = new Dictionary<string, (string, int)>();
        _profiles[profileId] = t;
        if (!_persist) return t;
        var path = PathFor(profileId);
        if (!File.Exists(path)) return t;
        try
        {
            int lines = 0;
            foreach (var raw in File.ReadLines(path))
            {
                lines++;
                try
                {
                    var l = JsonSerializer.Deserialize<Line>(raw);
                    if (l is null) continue;
                    if (!t.TryGetValue(l.Key, out var old) || old.Quality <= l.Quality) t[l.Key] = (l.Text, l.Quality);
                }
                catch (JsonException) { }
            }
            // Dosya şişmişse (aynı satırın eski kopyaları) sıkıştır.
            if (lines > t.Count * 2 + 1000) Compact(profileId, t);
        }
        catch (IOException) { }
        return t;
    }

    private void Compact(string profileId, Dictionary<string, (string Text, int Quality)> table)
    {
        var path = PathFor(profileId);
        var tmp = path + ".tmp";
        using (var w = new StreamWriter(tmp))
            foreach (var (k, v) in table)
                w.WriteLine(JsonSerializer.Serialize(new Line(k, v.Text, v.Quality)));
        File.Move(tmp, path, overwrite: true);
    }

    private StreamWriter Writer(string profileId)
    {
        if (_writers.TryGetValue(profileId, out var w)) return w;
        Directory.CreateDirectory(_directory);
        w = new StreamWriter(new FileStream(PathFor(profileId), FileMode.Append, FileAccess.Write, FileShare.Read)) { AutoFlush = true };
        _writers[profileId] = w;
        return w;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var w in _writers.Values) w.Dispose();
            _writers.Clear();
        }
    }
}
