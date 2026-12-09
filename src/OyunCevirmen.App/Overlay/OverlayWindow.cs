using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
public sealed partial class OverlayWindow : Window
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
        // Küçültülürse hemen geri gel (zamanlayıcıyı beklemeden).
        StateChanged += (_, _) =>
        {
            if (!_keyer && WindowState != WindowState.Normal)
                Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { WindowState = WindowState.Normal; ApplyTarget(); });
        };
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

    /// <summary>
    /// Katmanı ekran yakalayan programlarda (Parsec, OBS, Discord yayını) görünür yapar (true) ya da onlardan gizler (false).
    /// Görünürken <see cref="ExcludedFromCapture"/> false olur: okuma oyun penceresinden ya da katman kısa süre gizlenerek yapılır.
    /// </summary>
    public void SetVisibleToCapture(bool visible)
    {
        if (_hwnd == IntPtr.Zero || _keyer) return;
        if (visible)
        {
            Win32.SetWindowDisplayAffinity(_hwnd, 0);
            ExcludedFromCapture = false;
        }
        else
        {
            ExcludedFromCapture = Win32.SetWindowDisplayAffinity(_hwnd, Win32.WDA_EXCLUDEFROMCAPTURE);
        }
    }

    /// <summary>Tanılama: pencere tutamacı ve WPF'nin gördüğü boyut.</summary>
    public string Describe()
    {
        Win32.GetWindowRect(_hwnd, out var r);
        var dpi = VisualTreeHelper.GetDpi(this);
        return $"hwnd={r.Left},{r.Top},{r.Width}x{r.Height} wpf={ActualWidth:0}x{ActualHeight:0} dpi={dpi.DpiScaleX:0.##} görünür={IsVisible} durum={WindowState} öğe={_items.Count} bant={(_bar is not null)}";
    }

    /// <summary>Katmanın şu an kapladığı alan (oyun penceresi ya da ekranı; fiziksel piksel).</summary>
    public RECT Target => _target;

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
        // Win+D, "masaüstünü göster", ekran modu değişimi ya da başka programlar katmanı küçültebilir ya da yerinden oynatabilir:
        // küçültülmüş katman görünmez, çeviriler boşa çizilir. Kendini geri aç ve hedef alanı yeniden kapla.
        if (Win32.IsIconic(_hwnd) || WindowState != WindowState.Normal)
        {
            Win32.ShowWindow(_hwnd, Win32.SW_SHOWNOACTIVATE);
            WindowState = WindowState.Normal;
            ApplyTarget();
            return;
        }
        if (!_target.IsEmpty && Win32.GetWindowRect(_hwnd, out var r)
            && (r.Left != _target.Left || r.Top != _target.Top || r.Width != _target.Width || r.Height != _target.Height))
        {
            ApplyTarget();
            return;
        }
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

    /// <summary>
    /// Katmanda şu an çizili olan her şeyin (çeviri kutuları, altyazı bandı, alan çerçevesi, durum yazısı) ekrandaki
    /// dikdörtgenleri, fiziksel piksel. Okunacak alanda bunlardan biri yoksa katmanı gizlemeden okunabilir.
    /// </summary>
    public IReadOnlyList<RECT> ContentScreenRects()
    {
        var list = new List<RECT>();
        if (_hwnd == IntPtr.Zero || !IsVisible || Visibility != Visibility.Visible) return list;
        if (!Win32.GetWindowRect(_hwnd, out var win)) return list;
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        void Add(FrameworkElement? e)
        {
            if (e is null || !e.IsVisible || e.ActualWidth <= 0 || e.ActualHeight <= 0) return;
            Point p;
            try { p = e.TransformToAncestor(this).Transform(new Point(0, 0)); }
            catch (InvalidOperationException) { return; }
            list.Add(new RECT(
                win.Left + (int)Math.Floor(p.X * dpi.DpiScaleX) - 4,
                win.Top + (int)Math.Floor(p.Y * dpi.DpiScaleY) - 4,
                win.Left + (int)Math.Ceiling((p.X + e.ActualWidth) * dpi.DpiScaleX) + 4,
                win.Top + (int)Math.Ceiling((p.Y + e.ActualHeight) * dpi.DpiScaleY) + 4));
        }
        foreach (var (border, _) in _items.Values) Add(border);
        Add(_bar);
        Add(_regionFrame);
        Add(_status);
        return list;
    }

    public void ClearItems()
    {
        foreach (var (border, _) in _items.Values) _canvas.Children.Remove(border);
        _items.Clear();
        ClearBar();
    }

    // ---------------- Altyazı (bölge takibi) ----------------

    private (string Text, string? Source, TextBox? Box, double LineHeight, PackTag? Pack)? _lastSubtitle;
    private DispatcherTimer? _sampleTimer;

    /// <summary>
    /// Altyazı çevirisi: ayara göre bölgenin üstüne örter, üstüne ya da ekranın altına bant olarak koyar. Görünüm
    /// (renk, kenarlık, gölge, boyut, kaydırma, hizalama) ayarlardaki altyazı stilinden gelir.
    /// </summary>
    public void ShowSubtitle(string text, string? source, TextBox? textBox, double lineHeight, PackTag? pack = null) =>
        // Aynı cümlenin iyileşen çevirisi (hızlı → kaliteli) söndürülüp yeniden yakılmaz; titreme yapar.
        ShowSubtitle(text, source, textBox, lineHeight, animate: _bar is null || _lastSubtitle?.Source != source, pack);

    private void ShowSubtitle(string text, string? source, TextBox? textBox, double lineHeight, bool animate, PackTag? pack = null)
    {
        _sampleTimer?.Stop();
        RemoveBar(fade: animate);
        _lastSubtitle = (text, source, textBox, lineHeight, pack);
        var s = _settings();
        // Altyazı ayrı pencerede (ikinci monitör / kasa ekranı) gösteriliyor: oyunun üstüne çizme (istenmedikçe).
        var st = s.Subtitle ?? new SubtitleStyle();
        double w = Math.Max(1, ActualWidth), h = Math.Max(1, ActualHeight);
        var placement = textBox is null ? SubtitlePlacement.BottomBar : s.Placement;
        // Oyundaki altyazı bulunduysa çeviri her zaman onun üstüne yapışık kutuda çizilir (ayrı pencere açık olsa da;
        // o pencere başka ekrandaysa orada da görünür). Ayrı pencere açıkken oyunun altına ayrıca bant çizilmez.
        if (!_keyer && placement == SubtitlePlacement.BottomBar && s.SubtitleWindow is { Enabled: true, AlsoOnGame: false }
            && !SubtitleWindow.OnGame(s.SubtitleWindow, _target)) return;
        // Altyazının üstüne yapışan kutu İngilizce yazıyı gizlemeli: stil saydam olsa da zemin en az %97 dolu çizilir.
        if (placement == SubtitlePlacement.CoverRegion && st.BackgroundOpacity < 97)
        {
            st = st.Clone();
            st.BackgroundOpacity = 97;
        }
        double scale = Math.Clamp(st.Scale, SubtitleStyle.MinScale, SubtitleStyle.MaxScale);

        double fontSize = placement == SubtitlePlacement.BottomBar
            ? s.BarFontSize * scale * (h / 1080.0)
            : Math.Clamp(lineHeight * h * 0.80, 14, 80) * scale;
        fontSize = Math.Clamp(fontSize, 10, 200);

        double widthLimit = w * Math.Clamp(st.MaxWidthPercent, 20, 100) / 100.0;
        double maxWidth = placement == SubtitlePlacement.BottomBar
            ? widthLimit
            : Math.Max(textBox!.Value.Width * w * 1.15, Math.Min(widthLimit, 520 * scale));
        maxWidth = Math.Min(maxWidth, w - 16);

        _bar = SubtitleVisual.Build(st, text, s.ShowSourceInBar ? source : null, fontSize, maxWidth, pack);
        if (_coversHidden) _bar.Visibility = Visibility.Hidden; // "aslını göster" basılıyken yeni kutu da görünmesin
        _canvas.Children.Add(_bar);
        _bar.Measure(new Size(w, h));
        // Üstünü örterken İngilizce altyazının tamamı kapansın: kutu altyazı ne kadar genişse o kadar geniş, ne kadar
        // yüksekse o kadar yüksek olur ve tam üstüne oturur (arka plan varsa).
        if (placement == SubtitlePlacement.CoverRegion && st.BackgroundOpacity > 0)
        {
            double pad = Math.Max(6, fontSize * 0.3);
            _bar.MinWidth = Math.Min(textBox!.Value.Width * w + pad * 2, w - 16);
            _bar.MinHeight = Math.Min(textBox.Value.Height * h + pad * 1.4, h - 16);
            if (_bar.Child is FrameworkElement inner) inner.VerticalAlignment = VerticalAlignment.Center;
        }
        else if (placement != SubtitlePlacement.BottomBar && st.BackgroundOpacity > 0)
            _bar.MinWidth = Math.Min(textBox!.Value.Width * w, w - 16);
        _bar.Measure(new Size(w, h));
        var size = _bar.DesiredSize;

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
                left = st.Align switch
                {
                    SubtitleAlign.Left => (w - maxWidth) / 2,
                    SubtitleAlign.Right => (w + maxWidth) / 2 - size.Width,
                    _ => (w - size.Width) / 2,
                };
                top = h - h * s.BarBottomPercent / 100 - size.Height;
                break;
        }
        top -= h * st.OffsetPercent / 100.0;
        Canvas.SetLeft(_bar, Math.Clamp(left, 4, Math.Max(4, w - size.Width - 4)));
        Canvas.SetTop(_bar, Math.Clamp(top, 4, Math.Max(4, h - size.Height - 4)));
        if (animate && st.FadeMs > 0)
        {
            _bar.Opacity = 0;
            _bar.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(st.FadeMs)));
        }
    }

    /// <summary>Ekrandaki altyazıyı yeni ayarlarla yeniden çizer (boyut/konum kısayolu, ayar değişimi).</summary>
    public void RefreshSubtitle()
    {
        if (_lastSubtitle is not { } l) return;
        if (_cover is not null) FillCover(l.Text, l.Source, l.Box, l.LineHeight, l.Pack);
        else if (_bar is not null) ShowSubtitle(l.Text, l.Source, l.Box, l.LineHeight, animate: false, l.Pack);
    }

    /// <summary>
    /// Altyazı ekrandaysa yeni ayarla yeniden çizer; yoksa birkaç saniyeliğine örnek bir altyazı gösterir (kısayolla
    /// boyut/konum değiştirirken sonucu görmek için).
    /// </summary>
    public void PreviewSubtitle(string sample, string? source, TextBox? textBox, double lineHeight, double seconds = 2.5)
    {
        if (_bar is not null && _lastSubtitle is not null && _sampleTimer?.IsEnabled != true)
        {
            RefreshSubtitle();
            return;
        }
        ShowSubtitle(sample, source, textBox, lineHeight, animate: false);
        _sampleTimer ??= new DispatcherTimer();
        _sampleTimer.Stop();
        _sampleTimer.Interval = TimeSpan.FromSeconds(seconds);
        _sampleTimer.Tick -= SampleExpired;
        _sampleTimer.Tick += SampleExpired;
        _sampleTimer.Start();
    }

    private void SampleExpired(object? sender, EventArgs e)
    {
        _sampleTimer?.Stop();
        ClearBar();
    }

    public void ClearBar()
    {
        _lastSubtitle = null;
        RemoveBar(fade: true);
        ClearCover();
    }

    private void RemoveBar(bool fade)
    {
        var old = _bar;
        _bar = null;
        if (old is null) return;
        int ms = _settings().Subtitle?.FadeMs ?? 0;
        if (!fade || ms <= 0)
        {
            _canvas.Children.Remove(old);
            return;
        }
        var anim = new DoubleAnimation(0, TimeSpan.FromMilliseconds(ms));
        anim.Completed += (_, _) => _canvas.Children.Remove(old);
        old.BeginAnimation(OpacityProperty, anim);
    }

    // ---------------- Okuma alanı çerçevesi ----------------

    private Grid? _regionFrame;
    private DispatcherTimer? _regionTimer;

    /// <summary>
    /// Okunan alanı (canlı altyazı bölgesi) sarı kesikli çerçeve ve etiketle birkaç saniye gösterir; kullanıcı hangi
    /// alanın okunduğunu görsün. Tıklamaları engellemez, sonra kendiliğinden kalkar.
    /// </summary>
    public void FlashRegion(TextBox region, string label, double seconds = 3.5)
    {
        HideRegion();
        double w = Math.Max(1, ActualWidth), h = Math.Max(1, ActualHeight);
        var rect = new System.Windows.Shapes.Rectangle
        {
            Stroke = new SolidColorBrush(Color.FromRgb(255, 214, 10)),
            StrokeThickness = 4,
            StrokeDashArray = new DoubleCollection { 3, 1.5 },
            Fill = new SolidColorBrush(Color.FromArgb(28, 255, 214, 10)),
            Width = Math.Max(8, region.Width * w),
            Height = Math.Max(8, region.Height * h),
        };
        var tag = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(255, 214, 10)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 3, 8, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = label, Foreground = Brushes.Black, FontSize = 15, FontWeight = FontWeights.SemiBold },
        };
        _regionFrame = new Grid { IsHitTestVisible = false };
        var stack = new StackPanel();
        stack.Children.Add(tag);
        stack.Children.Add(rect);
        _regionFrame.Children.Add(stack);
        _canvas.Children.Add(_regionFrame);
        tag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        // Etiket çerçevenin üstüne; yer yoksa çerçeve ekranın en üstünden başlar, etiket onun içine biner.
        double top = region.Top * h - tag.DesiredSize.Height;
        if (top < 0) { stack.Children.Remove(tag); _regionFrame.Children.Add(tag); top = region.Top * h; tag.Margin = new Thickness(6); }
        Canvas.SetLeft(_regionFrame, region.Left * w);
        Canvas.SetTop(_regionFrame, top);
        Panel.SetZIndex(_regionFrame, 1000);

        _regionTimer?.Stop();
        _regionTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _regionTimer.Tick += (_, _) => HideRegion();
        _regionTimer.Start();
    }

    public void HideRegion()
    {
        _regionTimer?.Stop();
        if (_regionFrame is not null) _canvas.Children.Remove(_regionFrame);
        _regionFrame = null;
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
        double fontSize = Math.Clamp(item.LineHeight * h * 0.88 * s.FontScale, 11, 72);
        tb.FontSize = fontSize;
        // Kutu, orijinal yazıyı tamamen örtsün: OCR kutusu harflere sıkı oturur, biraz pay bırak.
        double padX = 6, padY = Math.Max(3, item.LineHeight * h * 0.22);
        double boxW = item.Box.Width * w + padX * 2;
        double boxH = item.Box.Height * h + padY * 2;
        double left = Math.Max(0, item.Box.Left * w - padX), top = Math.Max(0, item.Box.Top * h - padY);
        border.MinWidth = Math.Min(boxW, w - 8);
        border.MinHeight = Math.Min(boxH, h - 8);
        // Çeviri orijinal yazının genişliğinde kalır, sığmazsa alt satıra geçer (kutu yana değil aşağı büyür;
        // yana büyüyen kutu komşu yazıların üstüne biniyordu). Çok dar kutularda biraz pay bırakılır.
        // Tek satırlık kısa yazılar (menü, tuş ipucu) ikiye bölünmesin diye yana daha çok genişleyebilir.
        bool singleLine = item.Box.Height < item.LineHeight * 1.6;
        border.MaxWidth = Math.Min(singleLine ? Math.Max(boxW * 1.7, 280) : Math.Max(boxW * 1.12, 220), w - 8);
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
