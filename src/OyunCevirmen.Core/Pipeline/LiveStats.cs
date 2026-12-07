using OyunCevirmen.Core.Translation;

namespace OyunCevirmen.Core.Pipeline;

/// <summary>Ana sayfadaki "canlı akış" sayaçlarının anlık değeri (son 60 saniye).</summary>
/// <param name="LinesPerMinute">Son bir dakikada çevrilen satır.</param>
/// <param name="ReadyPercent">Bunların yüzde kaçı hazır geldi (yama, önbellek ya da zaten Türkçe).</param>
/// <param name="AverageSeconds">Ortalama çeviri süresi; kayıt yoksa null.</param>
/// <param name="Buckets">12 adet 5 saniyelik dilimde satır sayısı, eskiden yeniye.</param>
public readonly record struct LiveStatsSnapshot(int LinesPerMinute, int ReadyPercent, double? AverageSeconds, IReadOnlyList<int> Buckets);

/// <summary>Canlı çevirinin son bir dakikasını sayar (iş parçacığı güvenli).</summary>
public sealed class LiveStats
{
    public const int BucketCount = 12;
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(60);
    private readonly Queue<(DateTime At, bool Ready, double Seconds)> _items = new();
    private readonly object _lock = new();

    public void Record(TranslationOrigin origin, TimeSpan elapsed, DateTime at)
    {
        bool ready = origin is TranslationOrigin.Pack or TranslationOrigin.Cache or TranslationOrigin.Unchanged;
        lock (_lock) _items.Enqueue((at, ready, Math.Max(0, elapsed.TotalSeconds)));
    }

    public void Reset()
    {
        lock (_lock) _items.Clear();
    }

    public LiveStatsSnapshot Snapshot(DateTime now)
    {
        var buckets = new int[BucketCount];
        lock (_lock)
        {
            while (_items.Count > 0 && now - _items.Peek().At > Window) _items.Dequeue();
            if (_items.Count == 0) return new LiveStatsSnapshot(0, 0, null, buckets);
            int ready = 0;
            double total = 0;
            double slot = Window.TotalSeconds / BucketCount;
            foreach (var (at, r, sec) in _items)
            {
                if (r) ready++;
                total += sec;
                int fromEnd = (int)Math.Clamp((now - at).TotalSeconds / slot, 0, BucketCount - 1);
                buckets[BucketCount - 1 - fromEnd]++;
            }
            int n = _items.Count;
            return new LiveStatsSnapshot(n, (int)Math.Round(100.0 * ready / n), total / n, buckets);
        }
    }
}
