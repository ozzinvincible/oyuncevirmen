using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Text;

namespace OyunCevirmen.Core.Pipeline;

/// <summary>
/// Oyunun altyazı alanını kendisi öğrenir: ekranın alt yarısında hikâye yazısı (konuşma, cümle) gördükçe yerini not
/// eder; aynı bölgede iki farklı altyazı görünce alanı kilitler. Kutular kareye oranlıdır.
/// </summary>
public sealed class RegionLearner
{
    /// <summary>Alan sayılmak için grubun üst kenarı bu oranın altında olmalı (ekranın alt yarısı).</summary>
    public const double MinTop = 0.5;
    /// <summary>Kilitlenen alana her yönden eklenen pay: oyunun altyazı çerçevesi (kenar boşluğu, konuşan adı) da okunsun ve örtülsün.</summary>
    public const double Pad = 0.05;
    /// <summary>Bu kadar süre altyazı görülmezse yeniden aranır.</summary>
    public static readonly TimeSpan IdleAfter = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Alan otomatik aransın mı: ayar açık, kullanıcı bu oyunda alanı elle seçmemiş (eski sürümlerde çizilen genel ya da
    /// profil alanı da elle sayılır) ve alan henüz bulunmamış ya da otomatik bulunan alanda uzun süredir altyazı yok.
    /// </summary>
    public static bool ShouldSearch(AppSettings s, TimeSpan sinceSubtitle)
    {
        var p = s.ActiveProfile;
        if (!s.AutoDetectSubtitle || p.AutoOff) return false;
        if (p.Region is null) return s.Region == new AppSettings().Region;
        return p.RegionAuto && sinceSubtitle > IdleAfter;
    }

    private (string Key, TextBox Box)? _first;
    private DateTime? _lastSeen;

    public TextBox? Feed(IReadOnlyList<TextGroup> groups, DateTime now)
    {
        TextGroup? best = null;
        foreach (var g in StoryFilter.Apply(groups))
        {
            if (g.Box.Top < MinTop) continue;
            if (best is null || Length(g) > Length(best)) best = g;
        }
        if (best is null) return null;
        _lastSeen = now;

        var key = TextMatch.Normalize(string.Join(" ", best.Paragraphs));
        if (_first is not { } first)
        {
            _first = (key, best.Box);
            return null;
        }
        if (first.Key == key) return null;
        if (!SameArea(first.Box, best.Box))
        {
            _first = (key, best.Box); // başka yerde: yeni aday
            return null;
        }
        var u = first.Box.Union(best.Box);
        _first = null;
        return new TextBox(Math.Max(0, u.Left - Pad), Math.Max(0, u.Top - Pad), Math.Min(1, u.Right + Pad), Math.Min(1, u.Bottom + Pad));
    }

    /// <summary>Son altyazıdan bu yana <see cref="IdleAfter"/> geçti mi (hiç görülmediyse hayır).</summary>
    public bool Idle(DateTime now) => _lastSeen is { } t && now - t > IdleAfter;

    public void Reset()
    {
        _first = null;
        _lastSeen = null;
    }

    private static int Length(TextGroup g) => g.Paragraphs.Sum(p => p.Length);

    private static bool SameArea(TextBox a, TextBox b)
    {
        double ax = (a.Left + a.Right) / 2, bx = (b.Left + b.Right) / 2;
        double ay = (a.Top + a.Bottom) / 2, by = (b.Top + b.Bottom) / 2;
        bool verticalOverlap = Math.Min(a.Bottom, b.Bottom) > Math.Max(a.Top, b.Top);
        return Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by)) < 0.15 && verticalOverlap;
    }
}
