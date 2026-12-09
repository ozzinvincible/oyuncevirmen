namespace OyunCevirmen.Core.Pipeline;

/// <summary>
/// Canlı altyazının hız özeti: ekran okuma süreleri ve çevrilen her satırın ekrana gelme süresi. Belli aralıklarla
/// günlüğe yazılacak tek satırlık özet üretir (sonraki incelemede gerçek sayılar görülsün diye).
/// </summary>
public sealed class LiveTiming
{
    private readonly TimeSpan _interval;
    private readonly List<double> _reads = new();
    private readonly List<double> _translated = new();
    private int _cached, _packed;
    private DateTime _since;

    public LiveTiming(TimeSpan? interval = null, DateTime? start = null)
    {
        _interval = interval ?? TimeSpan.FromSeconds(60);
        _since = start ?? DateTime.UtcNow;
    }

    public void AddRead(TimeSpan elapsed)
    {
        lock (_reads) _reads.Add(elapsed.TotalMilliseconds);
    }

    /// <summary>Bir satırın çevirisi ekrana geldi (fromCache: önbellekten ya da hazır yamadan).</summary>
    public void AddTranslation(TimeSpan elapsed, bool fromCache, bool fromPack = false)
    {
        lock (_reads)
        {
            _translated.Add(elapsed.TotalMilliseconds);
            if (fromCache) _cached++;
            if (fromPack) _packed++;
        }
    }

    private readonly Queue<(double Exposed, double Turkish)> _latency = new();
    private readonly List<double> _minuteExposed = new(), _minuteTurkish = new();

    /// <summary>Bir altyazının gecikmesi: İngilizcenin ekranda açık kaldığı süre ve Türkçenin gelme süresi.</summary>
    public void AddLatency(TimeSpan exposed, TimeSpan toTurkish)
    {
        lock (_reads)
        {
            _latency.Enqueue((exposed.TotalMilliseconds, toTurkish.TotalMilliseconds));
            while (_latency.Count > 20) _latency.Dequeue();
            _minuteExposed.Add(exposed.TotalMilliseconds);
            _minuteTurkish.Add(toTurkish.TotalMilliseconds);
        }
    }

    /// <summary>Son 20 altyazının ortalama gecikmesi (ana sayfada gösterilir).</summary>
    public (double ExposedMs, double TurkishMs, int Count) Recent
    {
        get
        {
            lock (_reads)
                return _latency.Count == 0 ? (0, 0, 0) : (_latency.Average(l => l.Exposed), _latency.Average(l => l.Turkish), _latency.Count);
        }
    }

    /// <summary>Aralık dolduysa özeti verir ve sayaçları sıfırlar; dolmadıysa ya da hiç okuma yoksa null.</summary>
    public string? TakeSummary(DateTime now)
    {
        lock (_reads)
        {
            if (now - _since < _interval) return null;
            _since = now;
            if (_reads.Count == 0 && _translated.Count == 0) return null;
            var text = $"okuma {_reads.Count} kez, ort. {Avg(_reads)} ms (en çok {Max(_reads)} ms); " +
                       $"{_translated.Count} satır çevrildi, ekrana ort. {Avg(_translated)} ms (en çok {Max(_translated)} ms), " +
                       $"{_cached} önbellekten ({_packed} hazır yamadan)" +
                       (_minuteExposed.Count == 0 ? "" : $"; İngilizce açık kaldı ort. {Avg(_minuteExposed)} ms, Türkçe ort. {Avg(_minuteTurkish)} ms");
            _reads.Clear();
            _translated.Clear();
            _minuteExposed.Clear();
            _minuteTurkish.Clear();
            _cached = 0;
            _packed = 0;
            return text;
        }
    }

    private static string Avg(List<double> v) => v.Count == 0 ? "-" : Math.Round(v.Average()).ToString();
    private static string Max(List<double> v) => v.Count == 0 ? "-" : Math.Round(v.Max()).ToString();
}
