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
    private DateTime? _missingSince;

    /// <summary>Yazı bu kadar süre hiç okunmazsa altyazı kalkmış sayılır (tek karelik okuma kaçakları örtüyü söndürmesin).</summary>
    public static readonly TimeSpan GoneDelay = TimeSpan.FromMilliseconds(400);

    /// <summary>Türkçesi gösterilen örtü, yazı en son bu süreden yakın görüldüyse silinmez (hareketli sahnede okuma kaçakları).</summary>
    public static readonly TimeSpan KeepAfterSeen = TimeSpan.FromMilliseconds(1200);

    public static bool SeenRecently(DateTime now, DateTime lastSeen) => now - lastSeen < KeepAfterSeen;
    private readonly object _lock = new(); // döngü ve arayüz iş parçacığı birlikte kullanır

    public CoverStep Seen(string text, DateTime now)
    {
        lock (_lock)
        {
            var key = TextMatch.Normalize(text);
            if (key.Length == 0) return CoverStep.None;
            _missingSince = null;
            if (_key is not null && Same(key, _key))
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

    /// <summary>
    /// Aynı altyazının yeniden okuması mı: harf harf uzayan yazı, satırın biri kaçırılmış okuma ya da hareketli sahne
    /// üstünde birkaç harfi farklı okunmuş hali.
    /// </summary>
    private static bool Same(string key, string old) =>
        key == old || key.Contains(old, StringComparison.Ordinal) || old.Contains(key, StringComparison.Ordinal)
        || TextMatch.IsSimilar(key, old, 0.75) || TextMatch.IsSameSubtitle(key, old) || TextMatch.IsSameSubtitle(old, key);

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

    /// <summary>
    /// Bu okumada yazı yok. <see cref="GoneDelay"/> boyunca yoksa altyazı kalkmış sayılır; Türkçe hiç gelmediyse true
    /// (boş örtü hemen kaldırılmalı). Türkçe geldiyse kaldırmayı çağıran en az gösterme süresine göre yapar.
    /// </summary>
    public bool Gone(DateTime now)
    {
        lock (_lock)
        {
            if (_key is null) return false;
            _missingSince ??= now;
            if (now - _missingSince.Value < GoneDelay) return false;
            bool clearNow = !_translated;
            _key = null;
            _translated = false;
            _missingSince = null;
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
