using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Shell;
using OyunCevirmen.App.Capture;
using OyunCevirmen.App.Native;
using OyunCevirmen.Core.Server;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.Overlay;

/// <summary>
/// Ayrı altyazı penceresi. Türkçe altyazıyı oyunun üstüne değil, istenen yere gösterir: ikinci monitör, kasa içindeki
/// küçük ekran (ör. Lian Li), monitörün bir köşesi. Oyunu ana monitörde oynarken altyazı başka ekrandan okunur.
/// Yerleştirme kipinde sürüklenip kenarlarından boyutlandırılır; kilitliyken tıklamaları geçirir ve odak almaz.
/// Çevirileri <see cref="SubtitleHub"/>'dan alır (telefon ekranı ve OBS ile aynı kaynak).
/// </summary>
public sealed class SubtitleWindow : Window
{
    private const int WM_ENTERSIZEMOVE = 0x0231, WM_EXITSIZEMOVE = 0x0232;

    private readonly Func<AppSettings> _settings;
    private readonly SubtitleHub _hub;
    private readonly Func<bool> _isActive;
    private readonly Border _panel;
    private readonly StackPanel _stack;
    private readonly TextBlock _prev, _main, _source, _hint;
    private readonly Rectangle _frame;
    private readonly WindowChrome _chrome;
    private IntPtr _hwnd;
    private bool _editing;
    private bool _inSizeMove;
    private string _shownMain = "";
    private string _shownSource = "";

    /// <summary>Kullanıcı pencereyi taşıdı ya da boyutlandırdı (ayarlar güncellendi, kaydedilmeli).</summary>
    public event Action? Placed;

    public bool Editing => _editing;

    /// <summary>Zemin ve yazı şu an ekranda mı (çeviri kapalıyken görünmez).</summary>
    public bool ContentVisible => _panel.Visibility == Visibility.Visible;

    /// <param name="isActive">Bir çeviri modu çalışıyor mu. Çalışmıyorsa pencere (zemini dahil) görünmez; yalnızca
    /// yerleştirme kipinde ve örnek altyazı gösterilirken görünür.</param>
    public SubtitleWindow(Func<AppSettings> settings, SubtitleHub hub, Func<bool>? isActive = null)
    {
        _settings = settings;
        _hub = hub;
        _isActive = isActive ?? (() => true);
        Title = "Oyun Çevirmen — altyazı penceresi";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = 800;
        Height = 160;
        _chrome = new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(0),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        };
        WindowChrome.SetWindowChrome(this, _chrome);

        _prev = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Opacity = 0.45, Margin = new Thickness(0, 0, 0, 6) };
        _main = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontWeight = FontWeights.SemiBold };
        _source = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Opacity = 0.6, Margin = new Thickness(0, 6, 0, 0) };
        _stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _prev, _main, _source } };
        _hint = new TextBlock
        {
            Text = "ALTYAZI PENCERESİ · sürükleyip istediğiniz ekrana bırakın, kenarlarından boyutlandırın · bitince çift tıklayın",
            FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(0x8D, 0xEB, 0xD2)),
            Margin = new Thickness(12, 8, 12, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left,
            TextTrimming = TextTrimming.CharacterEllipsis, IsHitTestVisible = false,
        };
        _frame = new Rectangle
        {
            Stroke = new SolidColorBrush(Color.FromRgb(0x2F, 0xD3, 0xA8)), StrokeThickness = 3, StrokeDashArray = new DoubleCollection { 4, 3 },
            IsHitTestVisible = false,
        };
        var grid = new Grid();
        grid.Children.Add(new Border { Padding = new Thickness(24, 14, 24, 14), Child = _stack });
        grid.Children.Add(_frame);
        grid.Children.Add(_hint);
        _panel = new Border { Child = grid };
        Content = _panel;

        MouseLeftButtonDown += (_, e) =>
        {
            if (!_editing) return;
            if (e.ClickCount == 2) { SetEditing(false); Placed?.Invoke(); return; }
            try { DragMove(); } catch (InvalidOperationException) { }
        };
        SizeChanged += (_, _) => Fit();
        DpiChanged += (_, _) =>
        {
            // Monitörler arası DPI farkı: WPF pencereyi kendi önerdiği boyuta getirir; kullanıcı sürüklemiyorsa kayıtlı yere geri koy.
            if (!_inSizeMove) Dispatcher.BeginInvoke(ApplyPlacement);
        };
        _hub.Changed += OnHubChanged;
        Closed += (_, _) => _hub.Changed -= OnHubChanged;
        ApplyStyle();
        SetEditing(false);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        var ex = (long)Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
        ex |= Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE;
        Win32.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, new IntPtr(ex));
        // Pencere oyunun üstüne konursa kendi yazısını okuyup yeniden çevirmesin.
        Win32.SetWindowDisplayAffinity(_hwnd, Win32.WDA_EXCLUDEFROMCAPTURE);
        ApplyPlacement();
        SetEditing(_editing);
        Update();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_ENTERSIZEMOVE) _inSizeMove = true;
        else if (msg == WM_EXITSIZEMOVE)
        {
            _inSizeMove = false;
            if (Win32.GetWindowRect(_hwnd, out var r) && !r.IsEmpty)
            {
                var s = _settings().SubtitleWindow;
                (s.X, s.Y, s.Width, s.Height) = (r.Left, r.Top, r.Width, r.Height);
                Placed?.Invoke();
            }
        }
        return IntPtr.Zero;
    }

    /// <summary>Ekranda yeri hiç seçilmemişse: varsa ana monitör dışındaki en "şerit" biçimli ekranın tamamı (kasa ekranı), yoksa ana ekranın altı.</summary>
    public static RECT DefaultPlacement()
    {
        var monitors = ScreenCapture.Monitors();
        var others = monitors.Skip(1).OrderBy(m => m.Bounds.Height / (double)Math.Max(1, m.Bounds.Width)).ToList();
        if (others.Count > 0 && others[0].Bounds.Height / (double)Math.Max(1, others[0].Bounds.Width) < 0.4)
            return others[0].Bounds;
        var p = monitors[0].Bounds;
        int w = (int)(p.Width * 0.6), h = (int)(p.Height * 0.16);
        int x = p.Left + (p.Width - w) / 2, y = p.Bottom - h - (int)(p.Height * 0.04);
        return new RECT(x, y, x + w, y + h);
    }

    /// <summary>Kayıtlı yer bugünkü monitörlerden hiçbirine düşmüyorsa (ekran çıkarıldı) varsayılana döner.</summary>
    public static RECT EnsurePlacement(SubtitleWindowSettings s)
    {
        var r = new RECT(s.X, s.Y, s.X + s.Width, s.Y + s.Height);
        int cx = s.X + s.Width / 2, cy = s.Y + s.Height / 2;
        bool visible = s.Width > 40 && s.Height > 20 && ScreenCapture.Monitors()
            .Any(m => cx >= m.Bounds.Left && cx < m.Bounds.Right && cy >= m.Bounds.Top && cy < m.Bounds.Bottom);
        if (visible) return r;
        r = DefaultPlacement();
        (s.X, s.Y, s.Width, s.Height) = (r.Left, r.Top, r.Width, r.Height);
        return r;
    }

    public void ApplyPlacement()
    {
        if (_hwnd == IntPtr.Zero) return;
        var r = EnsurePlacement(_settings().SubtitleWindow);
        Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, r.Left, r.Top, r.Width, r.Height, Win32.SWP_NOACTIVATE);
    }

    /// <summary>Yerleştirme kipi: çerçeve ve ipucu görünür, sürüklenir/boyutlanır. Kapalıyken tıklamalar alttaki pencereye geçer.</summary>
    public void SetEditing(bool editing)
    {
        _editing = editing;
        _frame.Visibility = _hint.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        _chrome.ResizeBorderThickness = new Thickness(editing ? 10 : 0);
        Cursor = editing ? Cursors.SizeAll : null;
        if (_hwnd != IntPtr.Zero)
        {
            var ex = (long)Win32.GetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE);
            ex = editing ? ex & ~(long)Win32.WS_EX_TRANSPARENT : ex | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_LAYERED;
            Win32.SetWindowLongPtr(_hwnd, Win32.GWL_EXSTYLE, new IntPtr(ex));
        }
        Update();
    }

    /// <summary>Renk, saydamlık ve yazı ayarlarını yeniden uygular.</summary>
    public void ApplyStyle()
    {
        var s = _settings();
        var w = s.SubtitleWindow;
        var st = s.Subtitle ?? new SubtitleStyle();
        var bg = ParseColor(st.BackgroundColor, Color.FromRgb(0x0E, 0x12, 0x18));
        _panel.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(Math.Clamp(w.BackgroundOpacity, 0, 100) * 2.55), bg.R, bg.G, bg.B));
        var fg = new SolidColorBrush(ParseColor(st.TextColor, Colors.White));
        var family = new FontFamily(string.IsNullOrWhiteSpace(st.FontFamily) ? s.FontFamily : st.FontFamily);
        foreach (var t in new[] { _prev, _main, _source })
        {
            t.Foreground = fg;
            t.FontFamily = family;
        }
        Fit();
    }

    private void OnHubChanged() => Dispatcher.InvokeAsync(Update);

    private (string Main, string Source)? _sample;
    private System.Windows.Threading.DispatcherTimer? _sampleTimer;

    /// <summary>Görünümü denemek için bir süre örnek altyazı gösterir.</summary>
    public void ShowSample(string main, string source, TimeSpan duration)
    {
        _sample = (main, source);
        _sampleTimer?.Stop();
        _sampleTimer = new System.Windows.Threading.DispatcherTimer { Interval = duration };
        _sampleTimer.Tick += (_, _) => { _sampleTimer.Stop(); _sample = null; Update(); };
        _sampleTimer.Start();
        Update();
    }

    /// <summary>Yayındaki son altyazıyı (ve isteğe bağlı bir öncekini) gösterir.</summary>
    public void Update()
    {
        var w = _settings().SubtitleWindow;
        var state = _hub.Snapshot();
        string main = "", source = "";
        if (state.Mode == "altyazi" && state.Items.Count > 0)
        {
            main = string.Join("\n", state.Items.Select(i => i.Translation));
            source = string.Join("\n", state.Items.Select(i => i.Source));
        }
        // Geçmişin ilk satırı ekrandaki altyazının kendisidir; bir önceki onun altındaki.
        var history = state.History;
        int prevIndex = main.Length > 0 ? 1 : 0;
        string prev = w.ShowPrevious && history.Count > prevIndex ? history[prevIndex].Translation : "";
        if (prev == main) prev = "";

        if (_sample is { } sample)
        {
            (main, source) = sample;
            prev = "";
        }
        else if (_editing && main.Length == 0)
        {
            main = "Türkçe altyazı burada görünür";
            source = w.ShowSource ? "English subtitle appears here" : "";
        }
        _prev.Text = prev;
        _prev.Visibility = prev.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _source.Text = source;
        _source.Visibility = w.ShowSource && source.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Aynı İngilizce cümlenin çevirisi parça parça ya da önce hızlı sonra kaliteli gelir: her parçada söndürüp
        // yeniden yakmak titreme yapar. Yalnızca yeni bir cümle gelince (ya da boş ekrandan sonra) yumuşak geçiş yapılır.
        bool changed = main != _shownMain;
        bool newLine = changed && (source != _shownSource || _shownMain.Length == 0);
        // Çeviri kapalıyken bilgisayar ekranında boş zemin ya da eski altyazı kalmasın.
        bool hasLive = state.Mode == "altyazi" && state.Items.Count > 0;
        _panel.Visibility = _editing || _sample is not null || hasLive || _isActive() ? Visibility.Visible : Visibility.Hidden;
        _main.Text = main;
        _shownMain = main;
        _shownSource = source;
        Fit();
        if (newLine && main.Length > 0 && !_editing)
        {
            _main.Opacity = 0;
            _main.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
        }
    }

    /// <summary>Yazı boyutu ayardaki değerdir; metin pencereye sığmıyorsa sığana kadar küçültülür.</summary>
    private void Fit()
    {
        var w = _settings().SubtitleWindow;
        double width = ActualWidth - 48, height = ActualHeight - 28;
        if (width <= 0 || height <= 0) return;
        double size = Math.Clamp(w.FontSize, SubtitleWindowSettings.MinFont, SubtitleWindowSettings.MaxFont);
        for (int i = 0; i < 30; i++)
        {
            _main.FontSize = size;
            _prev.FontSize = size * 0.62;
            _source.FontSize = size * 0.5;
            _stack.Measure(new Size(width, double.PositiveInfinity));
            if (_stack.DesiredSize.Height <= height || size <= 12) break;
            size *= 0.9;
        }
    }

    private static Color ParseColor(string? hex, Color fallback)
    {
        try { return string.IsNullOrWhiteSpace(hex) ? fallback : (Color)ColorConverter.ConvertFromString(hex); }
        catch (FormatException) { return fallback; }
    }
}
