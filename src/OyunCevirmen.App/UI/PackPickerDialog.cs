using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OyunCevirmen.Core.Translation;

namespace OyunCevirmen.App.UI;

/// <summary>
/// Ana sayfadaki "Hazır Yama Seç" penceresi: bilgisayardaki oyun yamalarını listeler (aramalı); seçilen yama
/// etkin oyuna bağlanır. Ana pencerenin üstünü karartır, renkler etkin temadan gelir.
/// </summary>
public sealed class PackPickerDialog : Window
{
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");

    private readonly IReadOnlyList<PackEntry> _packs;
    private readonly string? _current;
    private readonly StackPanel _list = new();
    private readonly TextBox _search = new() { FontSize = 13.5, Padding = new Thickness(10, 7, 10, 7), BorderThickness = new Thickness(1) };

    /// <summary>Seçilen yama (pencere kapanınca); seçilmediyse null.</summary>
    public PackEntry? Selected { get; private set; }

    /// <summary>"Yeni oyun ekle" ile yazılan oyun adı (pencere kapanınca); yazılmadıysa null.</summary>
    public string? NewGameTitle { get; private set; }

    private readonly TextBox _newGame = new() { FontSize = 13.5, Padding = new Thickness(10, 7, 10, 7), BorderThickness = new Thickness(1), MaxLength = 80 };
    private readonly TextBlock _newGameError = new() { FontSize = 12, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed, Foreground = new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71)) };

    public PackPickerDialog(Window owner, IReadOnlyList<PackEntry> packs, string? currentPath, string profileName, bool shareLines = true, string? manualGame = null)
    {
        _packs = packs.Where(p => !p.IsPool).OrderBy(p => p.GameTitle, StringComparer.CurrentCultureIgnoreCase).ToList();
        _current = currentPath;
        Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Title = "Hazır Yama Seç";
        Background = new SolidColorBrush(Color.FromArgb(0xB4, 0x04, 0x06, 0x08));
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (owner.WindowState == WindowState.Maximized)
        {
            var wa = SystemParameters.WorkArea;
            (Left, Top, Width, Height) = (wa.Left, wa.Top, wa.Width, wa.Height);
        }
        else (Left, Top, Width, Height) = (owner.Left, owner.Top, owner.ActualWidth, owner.ActualHeight);
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        SetResourceReference(ForegroundProperty, "ThemeText");

        var icon = new TextBlock { Text = "", FontFamily = Icons, FontSize = 21, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "ThemeAccentText");
        var chip = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(14), Child = icon, VerticalAlignment = VerticalAlignment.Top };
        chip.SetResourceReference(Border.BackgroundProperty, "ThemeAccent22");
        var sub = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Text = $"Seçtiğin yama '{profileName}' için kullanılır; ekrandaki yazılar önce bu yamada aranır." };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
        var close = new Button { Width = 34, Height = 34, Cursor = Cursors.Hand, BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Top, ToolTip = "Kapat (Esc)",
            Content = new TextBlock { Text = "", FontFamily = Icons, FontSize = 12 } };
        close.Template = HowItWorksWindow.PillTemplate(10);
        close.SetResourceReference(BackgroundProperty, "ThemeSurface");
        close.SetResourceReference(ForegroundProperty, "ThemeMuted");
        close.Click += (_, _) => Close();

        var head = new DockPanel();
        DockPanel.SetDock(chip, Dock.Left);
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(chip);
        head.Children.Add(close);
        head.Children.Add(new StackPanel { Margin = new Thickness(14, 0, 14, 0), Children = { new TextBlock { FontFamily = Display, FontSize = 21, FontWeight = FontWeights.Bold, Text = "Hazır Yama Seç" }, sub } });

        _search.SetResourceReference(BackgroundProperty, "ThemeSurface");
        _search.SetResourceReference(BorderBrushProperty, "ThemeBorder");
        _search.SetResourceReference(ForegroundProperty, "ThemeText");
        _search.TextChanged += (_, _) => Fill();
        var hint = new TextBlock { Text = "Oyun ara…", FontSize = 13.5, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
        _search.TextChanged += (_, _) => hint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var searchBox = new Grid { Margin = new Thickness(0, 18, 0, 10), Children = { _search, hint } };

        // Kaydırma çubuğu gizli (sistem görünümü temaya uymuyor); fare tekerleğiyle kayar.
        var scroll = new ScrollViewer { MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = _list };

        var card = new Border
        {
            Width = 520, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), Padding = new Thickness(24, 22, 24, 20),
            Child = new StackPanel { Children = { head, SelectedGameCard(manualGame, currentPath), searchBox, scroll, NewGameBox(shareLines, manualGame) } },
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 50, ShadowDepth = 14, Opacity = 0.55, Color = Colors.Black },
        };
        card.SetResourceReference(Border.BackgroundProperty, "ThemeBg");
        card.SetResourceReference(Border.BorderBrushProperty, "ThemeBorder");
        card.MouseLeftButtonDown += (_, e) => e.Handled = true;
        card.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = new ScaleTransform(0.94, 0.94);
        card.RenderTransform = scale;
        card.Opacity = 0;
        Loaded += (_, _) =>
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
            _search.Focus();
        };

        Content = new Grid { Children = { card } };
        MouseLeftButtonDown += (_, _) => Close();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Fill();
    }

    /// <summary>
    /// Alttaki "Oyunun listede yok mu?" bölümü: oyunun tam adı yazılır; tanınmayan oyunun yeni satırları bu adla
    /// topluluk havuzuna gider, gece çevrilip o oyunun yaması olarak gelir.
    /// </summary>
    private UIElement NewGameBox(bool shareLines, string? manualGame)
    {
        var title = new TextBlock { Text = "Oyunun listede yok mu?", FontSize = 14, FontWeight = FontWeights.Bold };
        var note = new TextBlock
        {
            FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 10), LineHeight = 17,
            Text = shareLines
                ? "Oyunun adını eksiksiz yaz (ör. Ghost of Yōtei). Sistem oyunu tanımadıysa çevrilen yeni satırlar bu adla topluluk havuzuna gider; her gece çevrilip bu oyunun hazır yaması olarak herkese gelir."
                : "Oyunun adını eksiksiz yaz. Satırların havuza gitmesi için Oyunlar ve Yamalar sekmesinde \"Yamada olmayan satırları ortak havuza gönder\" açık olmalı (şu an kapalı).",
        };
        note.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
        if (!string.IsNullOrWhiteSpace(manualGame)) _newGame.Text = manualGame;
        _newGame.SetResourceReference(BackgroundProperty, "ThemeSurface");
        _newGame.SetResourceReference(BorderBrushProperty, "ThemeBorder");
        _newGame.SetResourceReference(ForegroundProperty, "ThemeText");
        var hint = new TextBlock { Text = "Oyunun tam adı", FontSize = 13.5, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            Visibility = _newGame.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
        _newGame.TextChanged += (_, _) => { hint.Visibility = _newGame.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; _newGameError.Visibility = Visibility.Collapsed; };
        _newGame.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; AddNewGame(); } };

        var add = new Button { Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(8, 0, 0, 0), BorderThickness = new Thickness(0), Cursor = Cursors.Hand, FontWeight = FontWeights.Bold,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new TextBlock { Text = "", FontFamily = Icons, FontSize = 12, VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = "Ekle", Margin = new Thickness(7, 0, 0, 0) } } } };
        add.Template = HowItWorksWindow.PillTemplate(10);
        add.SetResourceReference(BackgroundProperty, "ThemeAccentGradient");
        add.SetResourceReference(ForegroundProperty, "ThemeOnAccent");
        add.Click += (_, _) => AddNewGame();
        DockPanel.SetDock(add, Dock.Right);
        var row = new DockPanel { Children = { add, new Grid { Children = { _newGame, hint } } } };

        var line = new Border { Height = 1, Margin = new Thickness(0, 14, 0, 14) };
        line.SetResourceReference(Border.BackgroundProperty, "ThemeBorder");
        return new StackPanel { Children = { line, title, note, row, _newGameError } };
    }

    /// <summary>
    /// Hazır yaması olmayan, havuza katkı verilen seçili oyun: listede satırı olmadığından üstte "Seçili" kartıyla görünür.
    /// </summary>
    private static UIElement SelectedGameCard(string? manualGame, string? currentPath)
    {
        if (string.IsNullOrWhiteSpace(manualGame) || !string.IsNullOrWhiteSpace(currentPath)) return new Border();
        var glyph = new TextBlock { Text = "", FontFamily = Icons, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        glyph.SetResourceReference(TextBlock.ForegroundProperty, "ThemeAccentText");
        var right = new TextBlock { Text = "Seçili", FontSize = 11.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        right.SetResourceReference(TextBlock.ForegroundProperty, "ThemeAccentText");
        var sub = new TextBlock { Text = "Hazır yaması yok · çevrilen satırlar topluluk havuzuna gidiyor", FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
        DockPanel.SetDock(glyph, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        var card = new Border
        {
            Margin = new Thickness(0, 16, 0, 0), Padding = new Thickness(14, 10, 14, 10), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
            Child = new DockPanel { Children = { glyph, right, new StackPanel { Children = {
                new TextBlock { Text = manualGame, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, sub } } } },
        };
        card.SetResourceReference(Border.BackgroundProperty, "ThemeAccent1F");
        card.SetResourceReference(Border.BorderBrushProperty, "ThemeAccent55");
        return card;
    }

    private void AddNewGame()
    {
        var name = _newGame.Text.Trim();
        if (name.Length < 3 || Core.Settings.GameIdentity.Slug(name) is null)
        {
            _newGameError.Text = "Oyunun adını eksiksiz yaz (en az 3 harf; ör. \"Ghost of Yōtei\").";
            _newGameError.Visibility = Visibility.Visible;
            _newGame.Focus();
            return;
        }
        NewGameTitle = name;
        Close();
    }

    private void Fill()
    {
        _list.Children.Clear();
        var q = _search.Text.Trim();
        var shown = _packs.Where(p => q.Length == 0 || p.GameTitle.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (shown.Count == 0)
        {
            var none = new TextBlock { Text = _packs.Count == 0 ? "Bilgisayarda hazır yama yok. Önce 'Hazır Yamaları Güncelle'ye bas." : "Bu adla bir yama yok.", FontSize = 13, Margin = new Thickness(4, 8, 4, 8), TextWrapping = TextWrapping.Wrap };
            none.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
            _list.Children.Add(none);
            return;
        }
        foreach (var p in shown) _list.Children.Add(Row(p));
    }

    private UIElement Row(PackEntry p)
    {
        bool on = _current is not null && string.Equals(System.IO.Path.GetFullPath(_current), System.IO.Path.GetFullPath(p.Path), StringComparison.OrdinalIgnoreCase);
        var glyph = new TextBlock { Text = on ? "" : "", FontFamily = Icons, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        glyph.SetResourceReference(TextBlock.ForegroundProperty, "ThemeAccentText");
        var right = new TextBlock { Text = on ? "Kullanılıyor" : p.SizeText, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        right.SetResourceReference(TextBlock.ForegroundProperty, on ? "ThemeAccentText" : "ThemeMuted");
        DockPanel.SetDock(glyph, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        var b = new Button
        {
            Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(14, 11, 14, 11), BorderThickness = new Thickness(1),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = new DockPanel { Children = { glyph, right, new TextBlock { Text = p.GameTitle, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center } } },
        };
        b.Template = RowTemplate();
        b.SetResourceReference(ForegroundProperty, "ThemeText");
        b.SetResourceReference(BackgroundProperty, on ? "ThemeAccent1F" : "ThemeSurface");
        b.SetResourceReference(BorderBrushProperty, on ? "ThemeAccent55" : "ThemeBorder");
        b.Click += (_, _) => { Selected = p; Close(); };
        return b;
    }

    /// <summary>Satır düğmesi: içerik sola yaslı, üzerine gelince kenarlık tema rengine döner.</summary>
    private static ControlTemplate RowTemplate()
    {
        var t = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border), "B");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        t.VisualTree = border;
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension("ThemeAccent"), "B"));
        t.Triggers.Add(hover);
        return t;
    }
}
