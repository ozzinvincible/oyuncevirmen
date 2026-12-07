using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using OyunCevirmen.Core.Help;

namespace OyunCevirmen.App.UI;

/// <summary>
/// Ana sayfadaki "Nasıl çalışır?" penceresi: ana pencerenin üstünü karartır, ortada dört yolun (PS5, PC, PC tam ekran,
/// Türkçe dublaj) adım adım anlatımını gösterir. Son adımdaki düğme ilgili işi başlatır.
/// </summary>
public sealed class HowItWorksWindow : Window
{
    private static readonly Color Teal = Color.FromRgb(0x2F, 0xD3, 0xA8);
    private static readonly Color TealSoft = Color.FromRgb(0x5F, 0xE6, 0xC2);
    private static readonly Color Purple = Color.FromRgb(0x8B, 0x5C, 0xF6);
    private static readonly Color Amber = Color.FromRgb(0xFF, 0xB0, 0x3B);
    private static readonly Color Muted = Color.FromRgb(0x8E, 0x99, 0xA8);
    private static readonly Color Line = Color.FromRgb(0x26, 0x30, 0x3A);
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
    private static readonly FontFamily Body = new("Segoe UI Variable Text, Segoe UI");

    private readonly IReadOnlyList<HelpGuide> _guides;
    private readonly string _liveKey, _fullKey;
    private HelpGuide _guide;
    private int _step;

    private readonly Border _headChip = new() { Width = 46, Height = 46, CornerRadius = new CornerRadius(13) };
    private readonly TextBlock _headIcon = new() { FontFamily = Icons, FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _heading = new() { FontFamily = Display, FontSize = 23, FontWeight = FontWeights.Bold, Foreground = Brushes.White };
    private readonly TextBlock _intro = new() { FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly UniformGrid _tabs = new() { Rows = 1 };
    private readonly StackPanel _steps = new();
    private readonly Border _art = new() { CornerRadius = new CornerRadius(16), Padding = new Thickness(18), BorderThickness = new Thickness(1) };
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _counter = new() { FontSize = 12.5, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _back, _next, _action;

    /// <summary>Son adımdaki düğmeye basıldı (pencere kapanır).</summary>
    public event Action<HelpPath>? ActionRequested;

    /// <summary>Kurulum sihirbazı kipi: yalnız tek yol, sekmeler gizli, onay düğmesi son adımda; dışarı tıklamak kapatmaz.</summary>
    private readonly bool _wizard;

    /// <summary>Son adımdaki onay düğmesine basıldı mı?</summary>
    public bool Confirmed { get; private set; }

    public HowItWorksWindow(Window owner, HelpPath start, string liveKey, string fullKey, string regionKey, bool wizard = false)
    {
        _wizard = wizard;
        _guides = HowItWorksContent.Build(liveKey, fullKey, regionKey);
        _liveKey = liveKey;
        _fullKey = fullKey;
        _guide = _guides.First(g => g.Path == start);

        Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x05, 0x07, 0x0A));
        Title = "Nasıl çalışır?";
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = owner.Left;
        Top = owner.Top;
        Width = owner.ActualWidth;
        Height = owner.ActualHeight;
        if (owner.WindowState == WindowState.Maximized)
        {
            var wa = SystemParameters.WorkArea;
            (Left, Top, Width, Height) = (wa.Left, wa.Top, wa.Width, wa.Height);
        }
        _intro.Foreground = new SolidColorBrush(Muted);
        _counter.Foreground = new SolidColorBrush(Muted);
        _art.BorderBrush = new SolidColorBrush(Line);
        _art.Background = new RadialGradientBrush(Color.FromRgb(0x1D, 0x3B, 0x57), Color.FromRgb(0x11, 0x16, 0x1D))
        { GradientOrigin = new Point(0.7, 0), Center = new Point(0.7, 0), RadiusX = 1.2, RadiusY = 0.9 };

        _back = FooterButton("", "Geri", iconFirst: true);
        _next = FooterButton("", "İleri", iconFirst: false);
        _action = new Button { Style = null, Cursor = Cursors.Hand, Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(18, 10, 18, 10), BorderThickness = new Thickness(0), Foreground = Brushes.White };
        _action.Template = PillTemplate(11);
        _back.Click += (_, _) => Go(_step - 1);
        _next.Click += (_, _) => Go(_step + 1);
        _action.Click += (_, _) => { var p = _guide.Path; Confirmed = true; Close(); ActionRequested?.Invoke(p); };

        var close = new Button { Width = 34, Height = 34, Cursor = Cursors.Hand, Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x20, 0x28)), Foreground = new SolidColorBrush(Muted), BorderThickness = new Thickness(0),
            Content = new TextBlock { Text = "", FontFamily = Icons, FontSize = 12 }, VerticalAlignment = VerticalAlignment.Top, ToolTip = "Kapat (Esc)" };
        close.Template = PillTemplate(10);
        close.Click += (_, _) => Close();

        _headChip.Child = _headIcon;
        var head = new DockPanel { Margin = new Thickness(26, 22, 26, 0) };
        DockPanel.SetDock(_headChip, Dock.Left);
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(_headChip);
        head.Children.Add(close);
        head.Children.Add(new StackPanel { Margin = new Thickness(14, 0, 14, 0), Children = { _heading, _intro } });

        var tabsBox = new Border
        {
            Margin = new Thickness(26, 18, 26, 0), Padding = new Thickness(5), CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromRgb(0x0D, 0x10, 0x15)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x20, 0x26, 0x2E)), BorderThickness = new Thickness(1),
            Child = _tabs,
            Visibility = wizard ? Visibility.Collapsed : Visibility.Visible,
        };

        var body = new Grid { Margin = new Thickness(26, 20, 26, 8) };
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(370) });
        body.Children.Add(_steps);
        Grid.SetColumn(_art, 2);
        body.Children.Add(_art);

        var foot = new DockPanel { Margin = new Thickness(26, 14, 26, 20), LastChildFill = false };
        foot.Children.Add(_dots);
        foot.Children.Add(_counter);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Children = { _back, _next, _action } };
        DockPanel.SetDock(right, Dock.Right);
        foot.Children.Add(right);

        var panel = new StackPanel { Children = { head, tabsBox, body, new Border { Height = 1, Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x25, 0x2D)), Margin = new Thickness(0, 12, 0, 0) }, foot } };
        var dialog = new Border
        {
            Width = 940, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromRgb(0x12, 0x16, 0x1C)), BorderBrush = new SolidColorBrush(Line), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(22), Child = panel,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 60, ShadowDepth = 18, Opacity = 0.6, Color = Colors.Black },
        };
        dialog.MouseLeftButtonDown += (_, e) => e.Handled = true;
        var root = new Grid { Children = { dialog } };
        root.LayoutTransform = new ScaleTransform(1, 1);
        Content = new Viewbox { Stretch = Stretch.None, StretchDirection = StretchDirection.DownOnly, Child = root };
        SizeChanged += (_, _) => Fit(root);
        if (!wizard) MouseLeftButtonDown += (_, _) => Close();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (e.Key == Key.Right) Go(_step + 1);
            else if (e.Key == Key.Left) Go(_step - 1);
        };
        TextElement.SetForeground(this, Brushes.White);
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Render();
    }

    /// <summary>Pencere küçükse içerik sığacak kadar küçülür.</summary>
    private void Fit(FrameworkElement root)
    {
        root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var need = root.DesiredSize;
        double k = Math.Min(1, Math.Min((ActualWidth - 40) / Math.Max(1, need.Width), (ActualHeight - 40) / Math.Max(1, need.Height)));
        ((ScaleTransform)root.LayoutTransform).ScaleX = ((ScaleTransform)root.LayoutTransform).ScaleY = Math.Max(0.5, k);
    }

    /// <summary>Geliştirme görüntüleri için: belirli adımı gösterir.</summary>
    internal void ShowStep(int step) => Go(step);

    private void Go(int step)
    {
        if (step < 0 || step >= _guide.Steps.Count) return;
        _step = step;
        Render();
    }

    private void Select(HelpPath path)
    {
        _guide = _guides.First(g => g.Path == path);
        _step = 0;
        Render();
    }

    private Color Accent => _guide.Path == HelpPath.Dubbing ? Purple : Teal;

    private Brush AccentGradient => _guide.Path == HelpPath.Dubbing
        ? new LinearGradientBrush(Color.FromRgb(0x7C, 0x3A, 0xED), Color.FromRgb(0x4F, 0x46, 0xE5), 0)
        : new LinearGradientBrush(new GradientStopCollection
            { new(Color.FromRgb(0x0E, 0x8C, 0x73), 0), new(Color.FromRgb(0x13, 0x6B, 0x8E), 0.7), new(Color.FromRgb(0x1C, 0x3E, 0x91), 1) }, 0);

    private void Render()
    {
        _heading.Text = _guide.Heading;
        _intro.Text = _guide.Intro;
        _headIcon.Text = _guide.Path == HelpPath.Dubbing ? "" : "";
        _headIcon.Foreground = new SolidColorBrush(_guide.Path == HelpPath.Dubbing ? Color.FromRgb(0xC4, 0xB5, 0xFD) : TealSoft);
        _headChip.Background = new SolidColorBrush(Color.FromArgb(0x2E, Accent.R, Accent.G, Accent.B));

        _tabs.Children.Clear();
        foreach (var g in _guides)
        {
            bool on = g.Path == _guide.Path;
            var tab = new Button
            {
                Cursor = Cursors.Hand, Padding = new Thickness(10), BorderThickness = new Thickness(0), Margin = new Thickness(3, 0, 3, 0),
                Foreground = on ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x9A, 0xA4, 0xB2)),
                Background = on ? AccentGradient : Brushes.Transparent,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = TabIcon(g.Path), FontFamily = Icons, FontSize = 14, VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = g.Tab, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(9, 0, 0, 0) },
                    },
                },
            };
            tab.Template = PillTemplate(10);
            var path = g.Path;
            tab.Click += (_, _) => Select(path);
            _tabs.Children.Add(tab);
        }

        _steps.Children.Clear();
        for (int i = 0; i < _guide.Steps.Count; i++) _steps.Children.Add(StepRow(i));

        _art.Child = Art();
        _art.BorderBrush = new SolidColorBrush(Line);

        _dots.Children.Clear();
        for (int i = 0; i < _guide.Steps.Count; i++)
            _dots.Children.Add(new Border
            {
                Width = 22, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 6, 0),
                Background = new SolidColorBrush(i == _step ? Accent : i < _step ? Color.FromArgb(0x77, Accent.R, Accent.G, Accent.B) : Color.FromRgb(0x2B, 0x34, 0x40)),
            });
        _counter.Text = $"Adım {_step + 1} / {_guide.Steps.Count}";
        _back.IsEnabled = _step > 0;
        _back.Opacity = _step > 0 ? 1 : 0.45;
        _next.Visibility = _step < _guide.Steps.Count - 1 ? Visibility.Visible : Visibility.Collapsed;
        // Sihirbazda onay yalnız son adımda: kullanıcı adımları görmeden siteyi açmasın.
        _action.Visibility = !_wizard || _step == _guide.Steps.Count - 1 ? Visibility.Visible : Visibility.Collapsed;
        _action.Background = AccentGradient;
        _action.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new TextBlock { Text = _guide.Path == HelpPath.Dubbing ? "" : "", FontFamily = Icons, FontSize = 14, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = _guide.ActionText, FontSize = 13.5, FontWeight = FontWeights.Bold, Margin = new Thickness(9, 0, 0, 0) },
            },
        };
    }

    private static string TabIcon(HelpPath p) => p switch
    {
        HelpPath.Ps5 => "",
        HelpPath.Pc => "",
        HelpPath.FullScreen => "",
        _ => "",
    };

    private UIElement StepRow(int i)
    {
        var s = _guide.Steps[i];
        bool done = i < _step, on = i == _step;
        var number = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(17), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top,
            Background = new SolidColorBrush(done ? Accent : on ? Color.FromArgb(0xFF, (byte)(Accent.R * 0.45), (byte)(Accent.G * 0.45), (byte)(Accent.B * 0.45)) : Color.FromRgb(0x1A, 0x20, 0x28)),
            BorderBrush = new SolidColorBrush(done || on ? Accent : Color.FromRgb(0x2B, 0x34, 0x40)),
            Child = new TextBlock
            {
                Text = done ? "" : (i + 1).ToString(), FontFamily = done ? Icons : Body, FontSize = done ? 13 : 14, FontWeight = FontWeights.Bold,
                Foreground = done ? new SolidColorBrush(Color.FromRgb(0x05, 0x14, 0x0F)) : on ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x9A, 0xA4, 0xB2)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var text = new StackPanel
        {
            Margin = new Thickness(14, 1, 0, 0),
            Children =
            {
                new TextBlock { Text = s.Title, FontSize = 14.5, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = s.Text, FontSize = 12.5, Foreground = new SolidColorBrush(Muted), TextWrapping = TextWrapping.Wrap, LineHeight = 18, Margin = new Thickness(0, 3, 0, 0) },
            },
        };
        var row = new DockPanel { Children = { number, text } };
        DockPanel.SetDock(number, Dock.Left);
        var box = new Border
        {
            Padding = new Thickness(12, 11, 12, 11), CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 0, 4), Cursor = Cursors.Hand,
            BorderThickness = new Thickness(1), Child = row,
            Background = on ? new SolidColorBrush(Color.FromArgb(0x22, Accent.R, Accent.G, Accent.B)) : Brushes.Transparent,
            BorderBrush = on ? new SolidColorBrush(Color.FromArgb(0x44, Accent.R, Accent.G, Accent.B)) : Brushes.Transparent,
        };
        box.MouseLeftButtonDown += (_, e) => { e.Handled = true; Go(i); };
        return box;
    }

    // ---------------- Sağdaki çizimler ----------------

    private UIElement Art()
    {
        var (caption, content, tip) = (_guide.Path, _step) switch
        {
            (HelpPath.Ps5, 0) => ("PS5 ANA EKRANINDA", AccountsMock(), "Önemli: TV'de oynadığın hesapla bağlanırsan PS5 o oturumu kapatır, kumanda kopar ve altyazı çalışmaz. Bilgisayar her zaman ikinci hesapla bağlanır."),
            (HelpPath.Ps5, 1) => ("GİRİŞ PENCERESİNDE GÖRECEĞİN", SonyLoginMock(), "Şifreni yalnız adres çubuğunda sony.com görünen ve yeşil \"Sony'nin gerçek sayfası\" yazan pencereye yaz. Oyun Çevirmen şifreni görmez, saklamaz; senden asla e-postayla ya da başka bir sitede şifre istemez."),
            (HelpPath.Ps5, 2) => ("PS5 EKRANINDA GÖRECEĞİN", Mock("Uzaktan Oynatma · ikinci hesapla", "Aygıtı Eşle", CodeBoxes()), "PS5 ile bilgisayar aynı ağda olmalı. Kod 5 dakika geçerli; süresi geçerse PS5'te yeniden aç."),
            (HelpPath.Ps5, 3) or (HelpPath.Pc, 1) or (HelpPath.Dubbing, 3) => ("OKUNAN ALAN", RegionMock(), _guide.Path == HelpPath.Dubbing
                ? "Bu çerçeveyi capiche.gg'de çizersin; Oyun Çevirmen'deki okuma alanından bağımsızdır."
                : "Yalnız altyazı satırını içine al; fazlası okumayı yavaşlatır."),
            (HelpPath.Ps5, 4) or (HelpPath.Pc, 2) => ("KISAYOL", Keycap(_liveKey, "Çeviriyi aç / kapat"), "Oyundan çıkmadan çalışır; Türkçe altyazı seçtiğin ekranda belirir."),
            (HelpPath.Pc, 0) => ("OYUNDA", SubtitleMock("The bridge collapsed last winter.", null), "Oyunun ayarlarından İngilizce altyazıyı aç."),
            (HelpPath.Pc, 3) => ("ALTYAZI PENCERESİ", PlacementMock(), "İkinci monitör, kasa ekranı ya da oyunun altı: nereye bırakırsan orada kalır."),
            (HelpPath.FullScreen, 0) => ("BU BİLGİSAYARDA", SubtitleMock("Inventory · Map · Quests", "Envanter · Harita · Görevler"), "PS5 oyunlarında \"PS5'te başlat\"ı kullan."),
            (HelpPath.FullScreen, _) => ("KISAYOL", Keycap(_fullKey, _step == 1 ? "Tam ekranı başlat" : "Tam ekranı kapat"), "Ekrandaki her İngilizce yazı yerinde Türkçeye döner."),
            (HelpPath.Dubbing, 0) => ("TARAYICIDA", Mock("capiche.gg", "Ücretsiz hesap", FakeButton("Google ile giriş", Purple)), "Giriş bir kez yapılır; sonraki oyunlarda doğrudan \"Motoru çalıştır\"a geçersin."),
            (HelpPath.Dubbing, 1) => ("ANA SAYFADA", DubToggleMock(), "Dublaj açıkken PS5 penceresi gizlenmez; tarayıcı onu seçebilsin diye."),
            (HelpPath.Dubbing, 2) => ("TARAYICIDA GÖRECEĞİN", PickerMock(), "Listede birden fazla pencere varsa adında chiaki geçeni seç."),
            _ => ("SES", Keycap("", "Türkçe ses bilgisayardan", icon: true), "Oyunun İngilizce sesini kapalı tutarsan Türkçe ses karışmaz."),
        };
        // PS5'in ilk iki adımı uyarıdır: turuncu çerçeve ve ünlem.
        var warn = _guide.Path == HelpPath.Ps5 && _step <= 1;
        var tipColor = warn ? Amber : Accent;
        var tipBox = new Border
        {
            Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(12, 10, 12, 10), CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(warn ? (byte)0x1E : (byte)0x14, tipColor.R, tipColor.G, tipColor.B)), BorderBrush = new SolidColorBrush(Color.FromArgb(warn ? (byte)0x70 : (byte)0x38, tipColor.R, tipColor.G, tipColor.B)),
            Child = new DockPanel
            {
                Children =
                {
                    new TextBlock { Text = warn ? "\uE7BA" : "", FontFamily = Icons, FontSize = 15, Foreground = new SolidColorBrush(tipColor), Margin = new Thickness(0, 1, 10, 0) },
                    new TextBlock { Text = tip, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0xC9, 0xD2, 0xDC)) },
                },
            },
        };
        return new StackPanel
        {
            Children =
            {
                new TextBlock { Text = caption, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(0x7F, 0x8A, 0x99)), Margin = new Thickness(0, 0, 0, 12) },
                content,
                tipBox,
            },
        };
    }

    private static Border Screen(UIElement child) => new()
    {
        Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x0D, 0x12)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x2A, 0x34, 0x40)), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(12), Padding = new Thickness(16), Child = child,
    };

    private static UIElement Mock(string small, string big, UIElement body) => Screen(new StackPanel
    {
        Children =
        {
            new TextBlock { Text = small, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA4, 0xB2)) },
            new TextBlock { Text = big, FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 4, 0, 12) },
            body,
        },
    });

    private static UIElement FakeButton(string text, Color c) => new Border
    {
        HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(16, 9, 16, 9), CornerRadius = new CornerRadius(10), Background = new SolidColorBrush(c),
        Child = new TextBlock { Text = text, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(0x05, 0x14, 0x0F)) },
    };

    /// <summary>PS5 ana ekranındaki kullanıcılar: TV'de oynayan kendi hesabın ve bilgisayarın bağlandığı ikinci hesap.</summary>
    private static UIElement AccountsMock()
    {
        UIElement Profile(string glyph, string name, string role, Color c, bool second) => new StackPanel
        {
            Width = 120, Margin = new Thickness(6, 0, 6, 0),
            Children =
            {
                new Border
                {
                    Width = 58, Height = 58, CornerRadius = new CornerRadius(29), HorizontalAlignment = HorizontalAlignment.Center, BorderThickness = new Thickness(2),
                    BorderBrush = new SolidColorBrush(c), Background = new SolidColorBrush(Color.FromArgb(second ? (byte)0x30 : (byte)0x12, c.R, c.G, c.B)),
                    Child = new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 24, Foreground = new SolidColorBrush(c), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                },
                new TextBlock { Text = name, FontWeight = FontWeights.Bold, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) },
                new TextBlock { Text = role, FontSize = 11, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(c), Margin = new Thickness(0, 2, 0, 0) },
            },
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(Profile("", "Sen", "TV'de kumandayla oynar", Muted, false));
        row.Children.Add(Profile("", "İkinci hesap", "Bilgisayar bununla bağlanır", Teal, true));
        return Screen(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = "Kim oynuyor?", FontSize = 16, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) },
                row,
                new TextBlock { Text = "Ana ekran › Kullanıcı Ekle › Başla (ücretsiz yeni PSN hesabı)", FontSize = 12, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA4, 0xB2)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) },
            },
        });
    }

    /// <summary>Giriş penceresinin üstü: Sony'nin adresi, kilit ve "gerçek sayfa" işareti, altında Sony'nin alanları.</summary>
    private static UIElement SonyLoginMock()
    {
        var check = new TextBlock { FontSize = 11.5, Foreground = new SolidColorBrush(Teal), Margin = new Thickness(2, 6, 0, 0) };
        check.Inlines.Add(new System.Windows.Documents.Run("  ") { FontFamily = Icons });
        check.Inlines.Add(new System.Windows.Documents.Run("Sony'nin gerçek sayfası"));
        var lockIcon = new TextBlock { Text = "", FontFamily = Icons, FontSize = 13, Foreground = new SolidColorBrush(Teal), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(lockIcon, Dock.Left);
        var bar = new Border
        {
            CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 7, 10, 7), BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromRgb(0x10, 0x1E, 0x19)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x88, Teal.R, Teal.G, Teal.B)),
            Child = new DockPanel
            {
                Children =
                {
                    lockIcon,
                    new TextBlock { Text = "my.account.sony.com", FontWeight = FontWeights.SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center },
                },
            },
        };
        Border Field(string text) => new()
        {
            Height = 34, Margin = new Thickness(0, 8, 0, 0), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromRgb(0x15, 0x1B, 0x22)), BorderBrush = new SolidColorBrush(Line),
            Child = new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Muted) },
        };
        return Screen(new StackPanel
        {
            Children =
            {
                bar,
                check,
                new TextBlock { Text = "PlayStation hesabınla oturum aç", FontSize = 15, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 14, 0, 2) },
                Field("İkinci hesabın e-postası"),
                Field("Şifre  ••••••••"),
            },
        });
    }

    private static UIElement CodeBoxes()
    {
        var g = new UniformGrid { Rows = 1 };
        foreach (var d in "48192736")
            g.Children.Add(new Border
            {
                Height = 40, Margin = new Thickness(3), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(Color.FromRgb(0x15, 0x1B, 0x22)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0x2F, 0xD3, 0xA8)),
                Child = new TextBlock { Text = d.ToString(), FontSize = 19, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            });
        return new StackPanel
        {
            Children =
            {
                g,
                new TextBlock { Text = "Ayarlar › Sistem › Uzaktan Oynatma › Aygıtı Eşle", FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA4, 0xB2)), Margin = new Thickness(0, 10, 0, 0) },
            },
        };
    }

    private UIElement RegionMock()
    {
        var canvas = new Grid { Height = 170, ClipToBounds = true };
        canvas.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = new LinearGradientBrush(Color.FromRgb(0x1E, 0x1B, 0x3A), Color.FromRgb(0x3B, 0x22, 0x3F), 90),
        });
        canvas.Children.Add(new Polygon
        {
            Points = new PointCollection { new(0, 130), new(70, 80), new(130, 120), new(200, 70), new(290, 125), new(334, 100), new(334, 170), new(0, 170) },
            Fill = new SolidColorBrush(Color.FromRgb(0x2A, 0x1E, 0x33)),
        });
        var frame = new Border
        {
            Margin = new Thickness(36, 104, 36, 18), BorderBrush = new SolidColorBrush(Accent), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromArgb(0xC0, 0x08, 0x0A, 0x10)),
            Child = new TextBlock { Text = "MIRA: The bridge collapsed last winter.", FontSize = 11.5, Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
        };
        canvas.Children.Add(frame);
        canvas.Children.Add(new Border
        {
            Margin = new Thickness(46, 92, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Background = new SolidColorBrush(Accent), CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2, 7, 2),
            Child = new TextBlock { Text = "Okunan alan", FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(0x06, 0x14, 0x0F)) },
        });
        return canvas;
    }

    private static UIElement SubtitleMock(string en, string? tr) => Screen(new StackPanel
    {
        Children =
        {
            new TextBlock { Text = en, FontSize = 15, TextWrapping = TextWrapping.Wrap, Foreground = tr is null ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x9A, 0xA4, 0xB2)) },
            tr is null ? new TextBlock() : new TextBlock { Text = "→  " + tr, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap },
        },
    });

    private UIElement Keycap(string key, string label, bool icon = false) => Screen(new StackPanel
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        Children =
        {
            new Border
            {
                HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(22, 12, 22, 12), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1, 1, 1, 4),
                Background = new SolidColorBrush(Color.FromRgb(0x15, 0x1B, 0x22)), BorderBrush = new SolidColorBrush(Accent),
                Child = new TextBlock { Text = key, FontFamily = icon ? Icons : Display, FontSize = 26, FontWeight = FontWeights.Bold },
            },
            new TextBlock { Text = label, FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA4, 0xB2)), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) },
        },
    });

    private UIElement PlacementMock()
    {
        var g = new Grid { Height = 150 };
        g.Children.Add(new Border { Margin = new Thickness(0, 0, 0, 44), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Line), Background = new SolidColorBrush(Color.FromRgb(0x15, 0x1B, 0x22)),
            Child = new TextBlock { Text = "Oyun", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Muted) } });
        g.Children.Add(new Border { Height = 36, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(30, 0, 30, 0), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2), BorderBrush = new SolidColorBrush(Accent),
            Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x12, 0x18)),
            Child = new TextBlock { Text = "Köprü geçen kış çöktü.", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold } });
        return g;
    }

    private UIElement DubToggleMock() => Screen(new DockPanel
    {
        Children =
        {
            new TextBlock { Text = "", FontFamily = Icons, FontSize = 18, Foreground = new SolidColorBrush(Color.FromRgb(0xC4, 0xB5, 0xFD)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) },
            new Border { Width = 40, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(Purple), HorizontalAlignment = HorizontalAlignment.Right,
                Child = new Ellipse { Width = 16, Height = 16, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 3, 0) } },
            new StackPanel { Children = { new TextBlock { Text = "Türkçe dublaj", FontWeight = FontWeights.Bold }, new TextBlock { Text = "Ücretsiz · capiche.gg", FontSize = 11.5, Foreground = new SolidColorBrush(Muted) } } },
        },
    }.With(d => DockPanel.SetDock(d.Children[1], Dock.Right)));

    private UIElement PickerMock()
    {
        var list = new StackPanel { Children = { new TextBlock { Text = "capiche.gg bir pencereyi paylaşmak istiyor", FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA4, 0xB2)) } } };
        foreach (var (name, on) in new[] { ("Oyun Çevirmen", false), ("chiaki-ng · OyunCevirmen-PS5", true), ("Google Chrome", false) })
            list.Children.Add(new Border
            {
                Margin = new Thickness(0, 7, 0, 0), Padding = new Thickness(10, 8, 10, 8), CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(on ? Purple : Color.FromRgb(0x22, 0x2A, 0x33)), Background = new SolidColorBrush(on ? Color.FromArgb(0x1A, Purple.R, Purple.G, Purple.B) : Colors.Transparent),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        new Border { Width = 46, Height = 28, CornerRadius = new CornerRadius(5), Background = on
                            ? new LinearGradientBrush(Color.FromRgb(0x3B, 0x22, 0x3F), Color.FromRgb(0x1E, 0x1B, 0x3A), 90)
                            : new SolidColorBrush(Color.FromRgb(0x22, 0x2A, 0x33)) },
                        new TextBlock { Text = name, FontSize = 12.5, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center },
                    },
                },
            });
        list.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0),
            Children =
            {
                new Border { Padding = new Thickness(12, 5, 12, 5), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromRgb(0x2B, 0x34, 0x40)), Child = new TextBlock { Text = "İptal", FontSize = 12.5 } },
                new Border { Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 5, 12, 5), CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Purple), Child = new TextBlock { Text = "Paylaş", FontSize = 12.5, FontWeight = FontWeights.SemiBold } },
            },
        });
        return Screen(list);
    }

    private static Button FooterButton(string glyph, string text, bool iconFirst)
    {
        var icon = new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0xA4, 0xB2)), VerticalAlignment = VerticalAlignment.Center };
        var label = new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = iconFirst ? new Thickness(8, 0, 0, 0) : new Thickness(0, 0, 8, 0) };
        var b = new Button
        {
            Cursor = Cursors.Hand, Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(15, 9, 15, 9), Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromRgb(0x17, 0x1C, 0x23)), BorderBrush = new SolidColorBrush(Color.FromRgb(0x27, 0x30, 0x3A)), BorderThickness = new Thickness(1),
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { iconFirst ? icon : label, iconFirst ? label : icon } },
        };
        b.Template = PillTemplate(11);
        return b;
    }

    /// <summary>Yuvarlak köşeli, sistem görünümü olmayan düğme şablonu (üzerine gelince hafif aydınlanır).</summary>
    private static ControlTemplate PillTemplate(double radius)
    {
        var t = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border), "B");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        t.VisualTree = border;
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(OpacityProperty, 0.88));
        t.Triggers.Add(hover);
        return t;
    }
}

internal static class FluentExtensions
{
    public static T With<T>(this T item, Action<T> act)
    {
        act(item);
        return item;
    }
}
