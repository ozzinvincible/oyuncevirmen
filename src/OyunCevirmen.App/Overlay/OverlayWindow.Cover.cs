using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Text;
using TextBox = OyunCevirmen.Core.Text.TextBox;

namespace OyunCevirmen.App.Overlay;

/// <summary>
/// Canlı altyazı örtüsü: oyunun altyazı çerçevesi belirdiği anda üstüne tamamen dolu bir zemin çizilir (İngilizce hiç
/// okunmaz), Türkçe gelince aynı zeminin içine yazılır. İki katman: alttaki zemin her zaman %100 dolu ve rengi oyunun
/// panelinden alınır; üstteki yazı kullanıcının stilindedir (renk, yazı tipi, çizgi, gölge, konuşan rengi).
/// </summary>
public sealed partial class OverlayWindow
{
    private Border? _cover;
    private TextBox _coverPanel;
    private bool _coversHidden;
    private const double MinCoverFont = 12;

    /// <summary>Örtü ekranda mı (Türkçe bekleniyor ya da gösteriliyor).</summary>
    public bool HasCover => _cover is not null;

    /// <summary>
    /// Örtüyü <paramref name="panel"/> (kareye oranlı) üstüne anında çizer; zaten varsa yalnız büyütür (aynı altyazı
    /// sürerken kutu küçülüp titremesin). Türkçe henüz yoksa ortada nabız atan "…" görünür.
    /// </summary>
    /// <param name="fresh">Yeni bir altyazı: kutu sıfırlanır ve önceki Türkçe yerine bekleme işareti gelir.</param>
    public void ShowCover(TextBox panel, Color background, bool fresh = false, double cornerPx = 6)
    {
        if (_keyer) return;
        _sampleTimer?.Stop();
        RemoveBar(fade: false); // eski düz altyazı kutusu örtünün altında kalmasın
        background.A = 255;
        if (_cover is not null && fresh)
        {
            _coverPanel = panel;
            _cover.Background = SubtitleVisual.Frozen(new SolidColorBrush(background));
            _cover.Child = Waiting(panel);
            _lastSubtitle = null;
        }
        else if (_cover is null)
        {
            _coverPanel = panel;
            _cover = new Border
            {
                Background = SubtitleVisual.Frozen(new SolidColorBrush(background)),
                CornerRadius = new CornerRadius(cornerPx),
                IsHitTestVisible = false,
                Child = Waiting(panel),
                Visibility = _coversHidden ? Visibility.Hidden : Visibility.Visible,
            };
            _canvas.Children.Add(_cover);
        }
        else
        {
            _coverPanel = _coverPanel.Union(panel);
            if (_cover.Child is null or FrameworkElement { Tag: "bekliyor" }) _cover.Child = Waiting(_coverPanel);
        }
        PlaceCover();
    }

    /// <summary>
    /// Türkçeyi örtünün içine yazar (zemin yerinde kalır). Yazı kutuya sığana dek %10 adımlarla küçülür (en az 12 px);
    /// yine sığmazsa kutu aşağı doğru uzar. Örtü yoksa düz altyazı gibi gösterilir.
    /// </summary>
    public void FillCover(string text, string? source, TextBox? textBox, double lineHeight, PackTag? pack = null)
    {
        if (_cover is null)
        {
            ShowSubtitle(text, source, textBox, lineHeight, pack);
            return;
        }
        _lastSubtitle = (text, source, textBox, lineHeight, pack);
        var s = _settings();
        var st = (s.Subtitle ?? new SubtitleStyle()).Clone();
        st.BackgroundOpacity = 0; // zemin alttaki katmanda; yazı katmanı saydam
        double w = Math.Max(1, ActualWidth), h = Math.Max(1, ActualHeight);
        double boxW = _coverPanel.Width * w, boxH = _coverPanel.Height * h;
        double scale = Math.Clamp(st.Scale, SubtitleStyle.MinScale, SubtitleStyle.MaxScale);
        double font = Math.Clamp(Math.Clamp(lineHeight * h * 0.80, 14, 80) * scale, MinCoverFont, 200);
        var shown = SpeakerOnOwnLine(st, text);
        string? src = s.ShowSourceInBar ? source : null;

        Border visual;
        while (true)
        {
            visual = SubtitleVisual.Build(st, shown, src, font, Math.Max(40, boxW - font * 0.6), pack);
            visual.Measure(new Size(boxW, double.PositiveInfinity));
            if (visual.DesiredSize.Height <= boxH || font <= MinCoverFont) break;
            font = Math.Max(MinCoverFont, font * 0.9);
        }
        // En küçük yazıyla da sığmadı: kutu aşağı uzar (ekranın altını geçmeden).
        double needH = visual.DesiredSize.Height + font * 0.3;
        if (needH > boxH)
            _coverPanel = _coverPanel with { Bottom = Math.Min(1, _coverPanel.Top + needH / h) };
        visual.VerticalAlignment = VerticalAlignment.Center;
        visual.HorizontalAlignment = HorizontalAlignment.Stretch;
        _cover.Child = visual;
        PlaceCover();
    }

    /// <summary>Örtüyü ve içindeki yazıyı kaldırır.</summary>
    public void ClearCover()
    {
        var old = _cover;
        _cover = null;
        if (old is not null)
        {
            _canvas.Children.Remove(old);
            _lastSubtitle = null;
        }
    }

    /// <summary>"Aslını göster": basılı tutulurken örtü ve altyazı kutusu gizlenir, oyunun İngilizcesi görünür.</summary>
    public void SetCoversHidden(bool hidden)
    {
        _coversHidden = hidden;
        var v = hidden ? Visibility.Hidden : Visibility.Visible;
        if (_cover is not null) _cover.Visibility = v;
        if (_bar is not null) _bar.Visibility = v;
    }

    private void PlaceCover()
    {
        if (_cover is null) return;
        double w = Math.Max(1, ActualWidth), h = Math.Max(1, ActualHeight);
        _cover.Width = Math.Max(8, _coverPanel.Width * w);
        _cover.Height = Math.Max(8, _coverPanel.Height * h);
        Canvas.SetLeft(_cover, _coverPanel.Left * w);
        Canvas.SetTop(_cover, _coverPanel.Top * h);
    }

    /// <summary>Türkçe beklenirken ortada nabız atan üç nokta.</summary>
    private FrameworkElement Waiting(TextBox panel)
    {
        double h = Math.Max(1, ActualHeight);
        var st = _settings().Subtitle ?? new SubtitleStyle();
        var dots = new TextBlock
        {
            Text = "• • •",
            FontSize = Math.Clamp(panel.Height * h * 0.22, 12, 40),
            Foreground = SubtitleVisual.Frozen(new SolidColorBrush(ParseColor(st.TextColor, Colors.White))),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Tag = "bekliyor",
        };
        dots.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 0.9, TimeSpan.FromMilliseconds(450))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
        });
        return dots;
    }

    /// <summary>"ARTHUR: Gel buraya." → ad ayrı satırda, söz altında (oyunlardaki altyazı çerçevesi gibi).</summary>
    internal static string SpeakerOnOwnLine(SubtitleStyle st, string text)
    {
        text = text.Trim();
        var probe = st.Clone();
        probe.ColorSpeaker = true;
        int colon = SubtitleVisual.SpeakerLength(probe, text) - 1;
        if (colon <= 0 || colon + 1 >= text.Length) return text;
        return text[..(colon + 1)] + "\n" + text[(colon + 1)..].TrimStart();
    }
}
