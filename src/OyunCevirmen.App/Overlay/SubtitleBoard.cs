using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.Overlay;

/// <summary>
/// Ayrı altyazı penceresinin içi: arka plan, bir önceki satır, Türkçe altyazı ve isteğe bağlı İngilizce aslı.
/// Altyazı stilinin tamamını uygular (konuşan adı rengi, kalınlık, dış çizgi, gölge, satır aralığı, hizalama).
/// Pencere ve ayarlardaki önizleme aynı sınıfı kullanır; önizleme böylece pencerede görüneceğin aynısıdır.
/// </summary>
public sealed class SubtitleBoard : Border
{
    private static readonly Thickness Pad = new(24, 14, 24, 14);
    private readonly StackPanel _stack = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _prev, _source, _packLabel;
    private readonly Border _badgeHost = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 8, 0), IsHitTestVisible = false };
    private PackTag? _pack;
    private readonly ContentControl _mainHost = new() { Focusable = false, IsTabStop = false };
    private AppSettings? _s;
    private string _main = "";

    /// <summary>Ana yazı (animasyon için).</summary>
    public UIElement MainElement => _mainHost;

    public SubtitleBoard()
    {
        _prev = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.45, Margin = new Thickness(0, 0, 0, 6) };
        _source = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.6, Margin = new Thickness(0, 6, 0, 0) };
        _stack.Children.Add(_prev);
        _stack.Children.Add(_mainHost);
        _stack.Children.Add(_source);
        _packLabel = new TextBlock
        {
            Text = "✓ Hazır çeviri",
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x5E, 0xEA, 0xD4)),
            Margin = new Thickness(0, 6, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        _stack.Children.Add(_packLabel);
        var grid = new Grid();
        grid.Children.Add(new Border { Padding = Pad, Child = _stack });
        grid.Children.Add(_badgeHost);
        Child = grid;
        SizeChanged += (_, _) => Fit();
    }

    /// <summary>Renk, saydamlık ve yazı ayarlarını uygular.</summary>
    public void ApplyStyle(AppSettings s)
    {
        _s = s;
        var w = s.SubtitleWindow;
        var st = s.Subtitle ?? new SubtitleStyle();
        var bg = OverlayWindow.ParseColor(st.BackgroundColor, Color.FromRgb(0x0E, 0x12, 0x18));
        Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(w.BackgroundOpacity, 0, 100) * 2.55), bg.R, bg.G, bg.B));
        var fg = new SolidColorBrush(OverlayWindow.ParseColor(st.TextColor, Colors.White));
        var family = SubtitleVisual.FamilyOf(st, s.FontFamily);
        var align = SubtitleVisual.AlignOf(st);
        _packLabel.FontFamily = family;
        _packLabel.TextAlignment = align;
        foreach (var t in new[] { _prev, _source })
        {
            t.Foreground = fg;
            t.FontFamily = family;
            t.TextAlignment = align;
        }
        _prev.FontWeight = SubtitleVisual.WeightOf(st);
        Fit();
    }

    /// <summary>Gösterilecek yazılar. Boş olanlar gizlenir.</summary>
    public void SetText(string prev, string main, string source, PackTag? pack = null)
    {
        _pack = pack;
        _packLabel.Visibility = pack is null ? Visibility.Collapsed : Visibility.Visible;
        _prev.Text = prev;
        _prev.Visibility = prev.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _source.Text = source;
        _source.Visibility = source.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _main = main;
        Fit();
    }

    /// <summary>Yazı boyutu ayardaki değerdir; metin pencereye sığmıyorsa sığana kadar küçültülür.</summary>
    public void Fit()
    {
        if (_s is null) return;
        double width = ActualWidth - Pad.Left - Pad.Right, height = ActualHeight - Pad.Top - Pad.Bottom;
        if (width <= 0 || height <= 0) return;
        var st = _s.Subtitle ?? new SubtitleStyle();
        double size = Math.Clamp(_s.SubtitleWindow.FontSize, SubtitleWindowSettings.MinFont, SubtitleWindowSettings.MaxFont);
        for (int i = 0; i < 30; i++)
        {
            _mainHost.Content = _main.Length > 0 ? SubtitleVisual.MainText(st, _main, size, width) : null;
            _prev.FontSize = size * 0.62;
            _source.FontSize = size * 0.5;
            _packLabel.FontSize = Math.Max(11, size * 0.42);
            _stack.Measure(new Size(width, double.PositiveInfinity));
            if (_stack.DesiredSize.Height <= height || size <= 12) break;
            size *= 0.9;
        }
        // Oyun ikonu gösterilmez: hazır çeviri yalnız alttaki "Hazır çeviri" yazısıyla belirtilir.
        _badgeHost.Child = null;
    }
}
