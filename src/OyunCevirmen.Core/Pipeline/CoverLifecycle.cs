using OyunCevirmen.Core.Text;

namespace OyunCevirmen.Core.Pipeline;

public enum CoverStep { None, Show, Grow }

/// <summary>
/// Canlı altyazı örtüsünün durumu: yeni altyazı görülünce örtü hemen çizilir (Show), aynı altyazı sürerken yalnız
/// büyür (Grow; harf harf yazılan altyazılar da aynı sayılır). Türkçe gelmeden altyazı kaybolursa örtü hemen kalkar.
/// </summary>
public sealed class CoverLifecycle
{
    private string? _key;
    private bool _translated;
    private DateTime _firstSeen;
    private readonly object _lock = new(); // döngü ve arayüz iş parçacığı birlikte kullanır

    public CoverStep Seen(string text, DateTime now)
    {
        lock (_lock)
        {
            var key = TextMatch.Normalize(text);
            if (key.Length == 0) return CoverStep.None;
            if (_key is not null && (key == _key || key.StartsWith(_key, StringComparison.Ordinal) || _key.StartsWith(key, StringComparison.Ordinal)))
            {
                if (key.Length > _key.Length) _key = key;
                return CoverStep.Grow;
            }
            _key = key;
            _translated = false;
            _firstSeen = now;
            return CoverStep.Show;
        }
    }

    /// <summary>Türkçe ekrana geldi. İlk görülmeden bu yana geçen süreyi verir (aynı altyazıda yalnız ilk sefer).</summary>
    public TimeSpan? Translated(DateTime now)
    {
        lock (_lock)
        {
            if (_key is null || _translated) return null;
            _translated = true;
            return now - _firstSeen;
        }
    }

    /// <summary>Altyazı ekrandan kalktı. Türkçe hiç gelmediyse true (örtü hemen kaldırılmalı).</summary>
    public bool Gone()
    {
        lock (_lock)
        {
            if (_key is null) return false;
            bool clearNow = !_translated;
            _key = null;
            _translated = false;
            return clearNow;
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _key = null;
            _translated = false;
        }
    }
}
