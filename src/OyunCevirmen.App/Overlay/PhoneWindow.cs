using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using OyunCevirmen.App.Native;
using OyunCevirmen.App.Services;

namespace OyunCevirmen.App.Overlay;

/// <summary>
/// Oyun içi telefon çevirisinin ayrı penceresi: oyundaki telefonun mesajları Türkçe olarak, telefon gibi alt alta
/// listelenir. Başlığından sürüklenip istenen yere (ikinci monitör, ekran köşesi) konur, kenarlarından boyutlanır;
/// yeri ve boyutu kaydedilir. Ekran yakalamadan hariç tutulur, oyunun üstüne konsa da kendi yazısını okumaz.
/// </summary>
public sealed class PhoneWindow : Window
{
    private static readonly Brush Bg = new SolidColorBrush(Color.FromRgb(0x12, 0x14, 0x1A));
    private static readonly Brush Card = new SolidColorBrush(Color.FromRgb(0x1E, 0x22, 0x2B));
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0x2F, 0xD3, 0xA8));

    /// <summary>Gönderen adı: altyazıda "karaktere göre" renk seçildiyse o karakterin rengi, değilse vurgu rengi.</summary>
    private Brush SenderBrush(string sender)
    {
        var st = _c.Settings.Subtitle;
        if (st.SpeakerMode is not (Core.Settings.SpeakerColorMode.PerCharacter or Core.Settings.SpeakerColorMode.WholeLine)) return Accent;
        return new SolidColorBrush(OverlayWindow.ParseColor(Core.Settings.SpeakerPalette.ColorFor(st, sender), Colors.Gold));
    }
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x8A, 0x93, 0xA3));

    private readonly AppController _c;
    private readonly StackPanel _list = new();
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _status;
    private readonly Button _toggle;
    private IReadOnlyList<PhoneLine> _lines = Array.Empty<PhoneLine>();

    public PhoneWindow(AppController controller)
    {
        _c = controller;
        Title = "Oyun Çevirmen — telefon çevirisi";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        Topmost = true;
        ShowInTaskbar = true;
        Background = Bg;
        MinWidth = 260;
        MinHeight = 240;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        });

        var p = _c.Settings.Phone;
        Width = p.Width;
        Height = p.Height;
        if (p.Left is { } l && p.Top is { } t && IsOnScreen(l, t))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = l;
            Top = t;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - Width - 24;
            Top = wa.Top + 80;
        }

        // Başlık: sürükleme tutamağı + düğmeler
        var title = new DockPanel { Background = Brushes.Transparent, Margin = new Thickness(14, 10, 8, 6), Cursor = Cursors.SizeAll };
        var close = SmallButton("", "Pencereyi kapat (telefon çevirisi durur)");
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right);
        _toggle = SmallButton("", "Durdur");
        _toggle.Click += (_, _) => _c.TogglePhone();
        DockPanel.SetDock(_toggle, Dock.Right);
        var area = SmallButton("", "Telefon alanını yeniden seç");
        area.Click += async (_, _) => await _c.SelectPhoneRegionAsync();
        DockPanel.SetDock(area, Dock.Right);
        title.Children.Add(close);
        title.Children.Add(_toggle);
        title.Children.Add(area);
        title.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16, Foreground = Accent, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = "Telefon çevirisi", Margin = new Thickness(8, 0, 0, 0), FontSize = 14.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center },
            },
        });
        title.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && FindButton(d) is not null) return;
            try { DragMove(); } catch (InvalidOperationException) { }
            SavePlacement();
        };

        _status = new TextBlock { Margin = new Thickness(14, 0, 14, 6), FontSize = 12, Foreground = Muted, TextWrapping = TextWrapping.Wrap };
        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list, Padding = new Thickness(10, 0, 10, 10) };

        var root = new DockPanel();
        DockPanel.SetDock(title, Dock.Top);
        DockPanel.SetDock(_status, Dock.Top);
        root.Children.Add(title);
        root.Children.Add(_status);
        root.Children.Add(_scroll);
        Content = new Border { Background = Bg, BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0x2F, 0xD3, 0xA8)), BorderThickness = new Thickness(1), Child = root };

        _c.PhoneChanged += OnLines;
        _c.PhoneStatus += OnStatus;
        _c.StateChanged += OnState;
        _c.PhoneSelecting += OnSelecting;
        SizeChanged += (_, _) => SavePlacement();
        Closed += (_, _) =>
        {
            _c.PhoneChanged -= OnLines;
            _c.PhoneStatus -= OnStatus;
            _c.StateChanged -= OnState;
            _c.PhoneSelecting -= OnSelecting;
            _c.StopPhone();
            SavePlacement();
            _c.SaveSettings();
        };
        OnState();
        Render();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        Win32.SetWindowDisplayAffinity(hwnd, Win32.WDA_EXCLUDEFROMCAPTURE);
    }

    public void OnLines(IReadOnlyList<PhoneLine> lines)
    {
        _lines = lines;
        Render();
    }

    private void OnStatus(string text) => _status.Text = text;

    private void OnSelecting(bool selecting)
    {
        if (selecting) Hide();
        else Show();
    }

    private void OnState()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(OnState); return; }
        bool on = _c.PhoneRunning;
        ((TextBlock)_toggle.Content).Text = on ? "" : "";
        _toggle.ToolTip = on ? "Durdur" : "Başlat";
        if (!on && _status.Text.Length == 0) _status.Text = "Durduruldu.";
    }

    private void Render()
    {
        _list.Children.Clear();
        if (_lines.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = "Oyunda telefonu aç: ekrandaki mesajlar burada Türkçe görünür.",
                Foreground = Muted, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 8, 4, 0),
            });
            return;
        }
        bool english = _c.Settings.Phone.ShowEnglish;
        foreach (var line in _lines)
        {
            var stack = new StackPanel();
            if (line.Sender is { Length: > 0 } sender)
                stack.Children.Add(new TextBlock { Text = sender, Foreground = SenderBrush(sender), FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 3) });
            if (line.Source.Length > 0) stack.Children.Add(new TextBlock
            {
                Text = line.Turkish ?? line.Source,
                Foreground = line.Turkish is null ? Muted : Brushes.White,
                FontSize = 15, TextWrapping = TextWrapping.Wrap,
            });
            if (english && line.Turkish is not null && line.Turkish != line.Source)
                stack.Children.Add(new TextBlock { Text = line.Source, Foreground = Muted, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            _list.Children.Add(new Border { Background = Card, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 8), Child = stack });
        }
    }

    private void SavePlacement()
    {
        if (WindowState != WindowState.Normal || !IsLoaded) return;
        var p = _c.Settings.Phone;
        (p.Left, p.Top, p.Width, p.Height) = (Left, Top, ActualWidth, ActualHeight);
    }

    private static bool IsOnScreen(double left, double top) =>
        left >= SystemParameters.VirtualScreenLeft - 50 && top >= SystemParameters.VirtualScreenTop - 20
        && left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 60
        && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 40;

    private static Button SmallButton(string glyph, string tip) => new()
    {
        Content = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Foreground = Brushes.White },
        ToolTip = tip, Width = 30, Height = 28, Margin = new Thickness(4, 0, 0, 0), Cursor = Cursors.Hand,
        Background = new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(0),
    };

    private static Button? FindButton(DependencyObject d)
    {
        while (d is not null)
        {
            if (d is Button b) return b;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }
}
