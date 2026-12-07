using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OyunCevirmen.App.Native;
using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Text;

using TextBox = OyunCevirmen.Core.Text.TextBox;

namespace OyunCevirmen.App.Overlay;

/// <summary>Katmanda gösterilecek bir çeviri. Box: hedef alana (ekran/pencere) oranla.</summary>
public sealed record OverlayItem(string Id, string Text, TextBox Box, double LineHeight, bool Pending = false);

/// <summary>
/// Oyunun üstündeki saydam pencere. Tıklamaları oyuna geçirir, odak almaz, ekran yakalamaya girmez
/// (kendi yazısını okumaz). Keyer kipinde ise seçilen monitörü düz renkle (yeşil) doldurur ve yalnız çevirileri
/// gösterir; bu görüntü ATEM gibi bir karıştırıcıyla PS5 görüntüsünün üstüne bindirilir.
/// </summary>
public sealed class OverlayWindow : Window
{
    private readonly Func<AppSettings> _settings;
    private readonly bool _keyer;
    private readonly Canvas _canvas = new();
    private readonly Border _status;
    private readonly TextBlock _statusText;
    private readonly DispatcherTimer _statusTimer;
    private readonly DispatcherTimer _topmostTimer;
    private readonly Dictionary<string, (Border Border, OverlayItem Item)> _items = new();
    private Border? _bar;
    private RECT _target;
    private IntPtr _hwnd;

    public bool ExcludedFromCapture { get; private set; }

    public OverlayWindow(Func<AppSettings> settings, bool keyer = false, string keyColor = "#00FF00")
    {
        _settings = settings;
        _keyer = keyer;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = !keyer;
        Focusable = false;
        Title = keyer ? "Oyun Çevirmen — Keyer çıkışı" : "Oyun Çevirmen katmanı";
        if (keyer)
        {
            AllowsTransparency = false;
            Background = new SolidColorBrush(ParseColor(keyColor, Colors.Lime));
        }
        else
        {
            AllowsTransparency = true;
            Background = Brushes.Transparent;
        }
        Width = 10;
        Height = 10;

        _statusText = new TextBlock { Foreground = Brushes.White, FontSize = 15, FontFamily = new FontFamily("Segoe UI"), TextWrapping = TextWrapping.Wrap, MaxWidth = 520 };
        _status = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(225, 18, 24, 32)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 60, 200, 140)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 6, 12, 7),
            Child = _statusText,
            Visibility = Visibility.Collapsed,
        };
        var root = new Grid();
        root.Children.Add(_canvas);
        var statusHost = new Grid { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 18, 18, 0) };
        statusHost.Children.Add(_status);
        root.Children.Add(statusHost);
        Content = root;

        _statusTimer = new DispatcherTimer();
        _statusTimer.Tick += (_, _) => { _statusTimer.Stop(); _status.Visibility = Visibility.Collapsed; };
        _topmostTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _topmostTimer.Tick += (_, _) => KeepOnTop();
        SizeChanged += (_, _) => Relayout();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        if (!_keyer)
        {
            var ex = (long)Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
            ex |= Win32.WS_EX_TRANSPARENT | Win32.WS_EX_LAYERED | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE;
            Win32.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, new IntPtr(ex));
            // Kendi yazımızı yakalayıp yeniden çevirmeyelim.
            ExcludedFromCapture = Win32.SetWindowDisplayAffinity(_hwnd, Win32.WDA_EXCLUDEFROMCAPTURE);
            _topmostTimer.Start();
        }
        else
        {
            var ex = (long)Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
            Win32.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, new IntPtr(ex | Win32.WS_EX_TOOLWINDOW));
        }
        ApplyTarget();
    }

    /// <summary>Katmanın kaplayacağı alan (fiziksel piksel, ekran koordinatı).</summary>
    public void SetTarget(RECT rect)
    {
        if (rect.IsEmpty) return;
        bool changed = rect.Left != _target.Left || rect.Top != _target.Top || rect.Width != _target.Width || rect.Height != _target.Height;
        _target = rect;
        if (changed) ApplyTarget();
    }

    private void ApplyTarget()
    {
        if (_hwnd == IntPtr.Zero || _target.IsEmpty) return;
        Win32.SetWindowPos(_hwnd, _keyer ? IntPtr.Zero : Win32.HWND_TOPMOST, _target.Left, _target.Top, _target.Width, _target.Height,
            Win32.SWP_NOACTIVATE | (_keyer ? Win32.SWP_NOZORDER : 0));
    }

    private void KeepOnTop()
    {
        if (_hwnd == IntPtr.Zero || !IsVisible) return;
        Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
    }

    // ---------------- Kutulu çeviriler (tam ekran) ----------------

    public void ShowItems(IEnumerable<OverlayItem> items)
    {
        ClearItems();
        foreach (var it in items) AddItem(it);
    }

    public void AddItem(OverlayItem item)
    {
        if (_items.TryGetValue(item.Id, out var existing))
        {
            _canvas.Children.Remove(existing.Border);
            _items.Remove(item.Id);
        }
        var border = MakeBox(item.Text, item.Pending);
        _items[item.Id] = (border, item);
        _canvas.Children.Add(border);
        Place(border, item);
    }

    public void UpdateItem(string id, string text, bool pending = false)
    {
        if (!_items.TryGetValue(id, out var e)) return;
        var item = e.Item with { Text = text, Pending = pending };
        _canvas.Children.Remove(e.Border);
        var border = MakeBox(text, pending);
        _items[id] = (border, item);
        _canvas.Children.Add(border);
        Place(border, item);
    }

    public void RemoveItem(string id)
    {
        if (_items.Remove(id, out var e)) _canvas.Children.Remove(e.Border);
    }

    public bool HasItems => _items.Count > 0 || _bar is not null;

    public IReadOnlyCollection<string> ItemIds => _items.Keys.ToList();

    public void ClearItems()
    {
        foreach (var (border, _) in _items.Values) _canvas.Children.Remove(border);
        _items.Clear();
        ClearBar();
    }

    // ---------------- Altyazı (bölge takibi) ----------------

    /// <summary>Altyazı çevirisi: ayara göre bölgenin üstüne örter, üstüne ya da ekranın altına bant olarak koyar.</summary>
    public void ShowSubtitle(string text, string? source, TextBox? textBox, double lineHeight)
    {
        ClearBar();
        var s = _settings();
        var content = s.ShowSourceInBar && !string.IsNullOrWhiteSpace(source) ? text + "\n" + source : text;
        double w = Math.Max(1, ActualWidth), h = Math.Max(1, ActualHeight);
        var placement = textBox is null ? SubtitlePlacement.BottomBar : s.Placement;

        double fontSize = placement == SubtitlePlacement.BottomBar
            ? s.BarFontSize * s.FontScale * (h / 1080.0) * 1.0
            : Math.Clamp(lineHeight * h * 0.80 * s.FontScale, 14, 80);
        fontSize = Math.Clamp(fontSize, 12, 96);

        var tb = MakeText(content, fontSize);
        tb.TextAlignment = TextAlignment.Center;
        _bar = new Border
        {
            Background = new SolidColorBrush(BackgroundColor(s)),
            CornerRadius = new CornerRadius(fontSize * 0.25),
            Padding = new Thickness(fontSize * 0.5, fontSize * 0.18, fontSize * 0.5, fontSize * 0.22),
            Child = tb,
        };
        _canvas.Children.Add(_bar);

        double maxWidth = placement == SubtitlePlacement.BottomBar ? w * 0.8 : Math.Max(textBox!.Value.Width * w * 1.15, Math.Min(w * 0.8, 520));
        tb.MaxWidth = Math.Min(maxWidth, w - 16) - fontSize;
        _bar.Measure(new Size(w, h));
        var size = _bar.DesiredSize;
        if (placement != SubtitlePlacement.BottomBar) _bar.MinWidth = Math.Min(textBox!.Value.Width * w, w - 16);
        _bar.Measure(new Size(w, h));
        size = _bar.DesiredSize;

        double left, top;
        switch (placement)
        {
            case SubtitlePlacement.CoverRegion:
                left = textBox!.Value.CenterX * w - size.Width / 2;
                top = textBox.Value.CenterY * h - size.Height / 2;
                break;
            case SubtitlePlacement.AboveRegion:
                left = textBox!.Value.CenterX * w - size.Width / 2;
                top = textBox.Value.Top * h - size.Height - 6;
                break;
            default:
                left = (w - size.Width) / 2;
                top = h - h * s.BarBottomPercent / 100 - size.Height;
                break;
        }
        Canvas.SetLeft(_bar, Math.Clamp(left, 4, Math.Max(4, w - size.Width - 4)));
        Canvas.SetTop(_bar, Math.Clamp(top, 4, Math.Max(4, h - size.Height - 4)));
    }

    public void ClearBar()
    {
        if (_bar is not null) _canvas.Children.Remove(_bar);
        _bar = null;
    }

    // ---------------- Durum yazısı ----------------

    public void ShowStatus(string text, double seconds = 3)
    {
        _statusText.Text = text;
        _status.Visibility = Visibility.Visible;
        _statusTimer.Stop();
        if (seconds > 0)
        {
            _statusTimer.Interval = TimeSpan.FromSeconds(seconds);
            _statusTimer.Start();
        }
    }

    public void HideStatus()
    {
        _statusTimer.Stop();
        _status.Visibility = Visibility.Collapsed;
    }

    // ---------------- Yardımcılar ----------------

    private void Relayout()
    {
        foreach (var (border, item) in _items.Values) Place(border, item);
    }

    private Border MakeBox(string text, bool pending)
    {
        var s = _settings();
        var tb = MakeText(text, 16);
        if (pending) tb.Opacity = 0.75;
        return new Border
        {
            Background = new SolidColorBrush(BackgroundColor(s)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 1, 5, 2),
            BorderBrush = pending ? new SolidColorBrush(Color.FromArgb(160, 76, 195, 138)) : null,
            BorderThickness = pending ? new Thickness(0, 0, 0, 2) : new Thickness(0),
            Child = tb,
        };
    }

    private TextBlock MakeText(string text, double size)
    {
        var s = _settings();
        return new TextBlock
        {
            Text = text,
            Foreground = new SolidColorBrush(ParseColor(s.TextColor, Colors.White)),
            FontFamily = new FontFamily(string.IsNullOrWhiteSpace(s.FontFamily) ? "Segoe UI" : s.FontFamily),
            FontSize = size,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };
    }

    private void Place(Border border, OverlayItem item)
    {
        double w = Math.Max(1, ActualWidth), h = Math.Max(1, ActualHeight);
        var s = _settings();
        var tb = (TextBlock)border.Child;
        double fontSize = Math.Clamp(item.LineHeight * h * 0.78 * s.FontScale, 11, 72);
        tb.FontSize = fontSize;
        // Kutu, orijinal yazıyı tamamen örtsün: OCR kutusu harflere sıkı oturur, biraz pay bırak.
        double padX = 6, padY = Math.Max(3, item.LineHeight * h * 0.22);
        double boxW = item.Box.Width * w + padX * 2;
        double boxH = item.Box.Height * h + padY * 2;
        double left = Math.Max(0, item.Box.Left * w - padX), top = Math.Max(0, item.Box.Top * h - padY);
        border.MinWidth = Math.Min(boxW, w - 8);
        border.MinHeight = Math.Min(boxH, h - 8);
        border.MaxWidth = Math.Min(Math.Max(boxW * 1.6, 280), w - 8);
        border.Measure(new Size(w, h));
        var size = border.DesiredSize;
        if (left + size.Width > w - 4) left = Math.Max(4, w - 4 - size.Width);
        if (top + size.Height > h - 4) top = Math.Max(4, h - 4 - size.Height);
        Canvas.SetLeft(border, left);
        Canvas.SetTop(border, top);
    }

    private static Color BackgroundColor(AppSettings s)
    {
        var c = ParseColor(s.BackgroundColor, Color.FromRgb(14, 18, 24));
        c.A = (byte)Math.Clamp(s.BackgroundOpacity * 255 / 100, 0, 255);
        return c;
    }

    public static Color ParseColor(string? value, Color fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(value) && ColorConverter.ConvertFromString(value) is Color c) return c;
        }
        catch (FormatException) { }
        return fallback;
    }
}
