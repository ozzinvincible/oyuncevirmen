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
    private readonly Func<RECT?> _game;
    private readonly SubtitleBoard _panel;
    private readonly TextBlock _hint;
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
    /// <param name="game">Çevirinin okunduğu oyun ekranı (yoksa null). Pencere oyunun üstündeyse kendisi görünmez;
    /// çeviri oyundaki altyazının üstüne yapışan kutuda gösterilir.</param>
    public SubtitleWindow(Func<AppSettings> settings, SubtitleHub hub, Func<bool>? isActive = null, Func<RECT?>? game = null)
    {
        _settings = settings;
        _hub = hub;
        _isActive = isActive ?? (() => true);
        _game = game ?? (() => null);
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

        _panel = new SubtitleBoard();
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
        grid.Children.Add(_panel);
        grid.Children.Add(_frame);
        grid.Children.Add(_hint);
        Content = grid;

        MouseLeftButtonDown += (_, e) =>
        {
            if (!_editing) return;
            if (e.ClickCount == 2) { SetEditing(false); Placed?.Invoke(); return; }
            try { DragMove(); } catch (InvalidOperationException) { }
        };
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

    /// <summary>Altyazı penceresi oyun ekranının üstünde mi (alanının yarıdan çoğu oyunun içinde).</summary>
    public static bool OnGame(SubtitleWindowSettings s, RECT game)
    {
        if (game.IsEmpty || s.Width <= 0 || s.Height <= 0) return false;
        long iw = Math.Min(s.X + s.Width, game.Right) - Math.Max(s.X, game.Left);
        long ih = Math.Min(s.Y + s.Height, game.Bottom) - Math.Max(s.Y, game.Top);
        if (iw <= 0 || ih <= 0) return false;
        return iw * ih * 2 > (long)s.Width * s.Height;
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

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref RECT rect, uint flags);
    [System.Runtime.InteropServices.DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    /// <summary>Pencerenin ekrandaki boyutu, WPF birimiyle (o ekranın ölçeğine göre). Önizleme bu oranda çizilir.</summary>
    public static Size DipSize(SubtitleWindowSettings s)
    {
        var r = EnsurePlacement(s);
        double scale = 1;
        try
        {
            var mon = MonitorFromRect(ref r, 2 /* MONITOR_DEFAULTTONEAREST */);
            if (mon != IntPtr.Zero && GetDpiForMonitor(mon, 0, out var dx, out _) == 0 && dx > 0) scale = dx / 96.0;
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        return new Size(Math.Max(1, r.Width / scale), Math.Max(1, r.Height / scale));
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
    public void ApplyStyle() => _panel.ApplyStyle(_settings());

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

    /// <summary>
    /// Bir önceki diyalog: geçmişte ekrandaki İngilizce satırdan farklı olan en yeni satır. Aynı cümlenin önce hızlı
    /// sonra iyileştirilmiş çevirisi (ya da okunurken uzayan hali) geçmişe ayrı düşer; onlar "önceki" sayılmaz.
    /// </summary>
    private static string PreviousLine(IReadOnlyList<Core.Server.HistoryLine> history, IReadOnlyList<string> current)
    {
        static string Norm(string s) => new string(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        var now = current.Select(Norm).Where(n => n.Length > 0).ToList();
        foreach (var h in history)
        {
            var n = Norm(h.Source);
            if (n.Length == 0 || now.Any(c => c == n || c.StartsWith(n, StringComparison.Ordinal) || n.StartsWith(c, StringComparison.Ordinal))) continue;
            return h.Translation;
        }
        return "";
    }

    /// <summary>Yayındaki son altyazıyı (ve isteğe bağlı bir öncekini) gösterir.</summary>
    public void Update()
    {
        var w = _settings().SubtitleWindow;
        var state = _hub.Snapshot();
        string main = "", source = "";
        PackTag? pack = null;
        if (state.Mode == "altyazi" && state.Items.Count > 0)
        {
            main = string.Join("\n", state.Items.Select(i => i.Translation));
            if (state.Items[0] is { PackId: { } pid } first) pack = new PackTag(pid, first.Pack ?? pid);
            source = string.Join("\n", state.Items.Select(i => i.Source));
        }
        string prev = w.ShowPrevious ? PreviousLine(state.History, main.Length > 0 ? state.Items.Select(i => i.Source).ToList() : []) : "";
        if (prev == main) prev = "";

        if (_sample is { } sample)
        {
            (main, source) = sample;
            prev = "";
            pack = null;
        }
        else if (_editing && main.Length == 0)
        {
            main = "Türkçe altyazı burada görünür";
            source = w.ShowSource ? "English subtitle appears here" : "";
        }
        // Aynı İngilizce cümlenin çevirisi parça parça ya da önce hızlı sonra kaliteli gelir: her parçada söndürüp
        // yeniden yakmak titreme yapar. Yalnızca yeni bir cümle gelince (ya da boş ekrandan sonra) yumuşak geçiş yapılır.
        bool changed = main != _shownMain;
        bool newLine = changed && (source != _shownSource || _shownMain.Length == 0);
        // Zemin yalnızca ekranda altyazı varken görünür: altyazı yokken boş siyah şerit kalmasın. Pencere oyunun üstüne
        // konmuşsa çeviri zaten oyundaki altyazının üstüne yapışık kutuda gösterilir; pencere ikinci kez göstermez.
        bool onGame = _game() is { } g && OnGame(w, g);
        bool show = _editing || _sample is not null || main.Length > 0 && _isActive() && !onGame;
        _panel.Visibility = show ? Visibility.Visible : Visibility.Hidden;
        _panel.SetText(prev, main, w.ShowSource ? source : "", main.Length > 0 ? pack : null);
        _shownMain = main;
        _shownSource = source;
        if (newLine && main.Length > 0 && !_editing)
        {
            _panel.MainElement.Opacity = 0;
            _panel.MainElement.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
        }
    }

}
