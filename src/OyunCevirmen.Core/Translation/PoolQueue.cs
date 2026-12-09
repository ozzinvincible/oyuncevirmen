using OyunCevirmen.Core.Text;

namespace OyunCevirmen.Core.Translation;

/// <summary>
/// Topluluk havuzuna gidecek satırların kuyruğu: hazır yamada olmayan diyalog satırları oyun oyun toplanır, aynı
/// satır bir oturumda bir kez gönderilir, bozuk OCR ve kısa satırlar alınmaz. Ağ işi yapmaz (App'teki PoolReporter yapar).
/// </summary>
public sealed class PoolQueue
{
    public const int BatchSize = 50;
    public const int MaxQueued = 500;
    public const int MaxSeen = 20000;

    private readonly object _lock = new();
    private readonly Dictionary<string, List<string>> _pending = new();
    private readonly HashSet<string> _seen = new();

    public int Count { get { lock (_lock) return _pending.Values.Sum(v => v.Count); } }

    /// <summary>Satırı uygunsa kuyruğa ekler (konuşmacı adı atılır). Eklendiyse true.</summary>
    public bool Add(string gameId, string text)
    {
        var body = OcrCleaner.CleanLine(Speaker.Split(text ?? "").Body).Trim();
        if (!Acceptable(body)) return false;
        var key = gameId + "|" + TextMatch.Normalize(body);
        lock (_lock)
        {
            if (_seen.Count >= MaxSeen) _seen.Clear();
            if (!_seen.Add(key)) return false;
            if (_pending.Values.Sum(v => v.Count) >= MaxQueued) return false;
            if (!_pending.TryGetValue(gameId, out var list)) _pending[gameId] = list = new List<string>();
            list.Add(body);
            return true;
        }
    }

    /// <summary>Havuza uygun bir diyalog satırı mı: 8–300 karakter, en az 3 kelime, bozuk OCR değil.</summary>
    public static bool Acceptable(string body)
    {
        if (body.Length is < 8 or > 300) return false;
        if (body.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length < 3) return false;
        if (!OcrCleaner.IsWords(body) || OcrCleaner.LooksLikeJunk(body) || OcrCleaner.NoiseCount(body) > 0) return false;
        return true;
    }

    /// <summary>Gönderilecek bir sonraki parti (en çok 50 satır, tek oyun); kuyruk boşsa null.</summary>
    public (string Game, List<string> Lines)? Take()
    {
        lock (_lock)
        {
            foreach (var (game, list) in _pending)
            {
                if (list.Count == 0) continue;
                var batch = list.Take(BatchSize).ToList();
                list.RemoveRange(0, batch.Count);
                if (list.Count == 0) _pending.Remove(game);
                return (game, batch);
            }
            return null;
        }
    }

    /// <summary>Gönderilemeyen partiyi geri koyar (sınır aşılırsa atılır).</summary>
    public void Return(string game, List<string> lines)
    {
        lock (_lock)
        {
            if (_pending.Values.Sum(v => v.Count) + lines.Count > MaxQueued) return;
            if (!_pending.TryGetValue(game, out var list)) _pending[game] = list = new List<string>();
            list.InsertRange(0, lines);
        }
    }
}
