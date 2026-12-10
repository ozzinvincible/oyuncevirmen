using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.UI;

/// <summary>Tema sayfası: hazır temalar (Siyah, Beyaz ve oyun temaları; oyun temalarında arka plan görseli) ve özelleştirilebilir renk skalası.</summary>
public partial class MainWindow
{
    private readonly Dictionary<string, Button> _themeCards = new();
    private readonly Dictionary<string, ColorField> _themeFields = new();
    private bool _themeSyncing;

    private void SetupTheme()
    {
        foreach (var t in Themes.All)
        {
            var card = BuildThemeCard(t);
            _themeCards[t.Id] = card;
            ThemePresets.Children.Add(card);
        }

        var changed = DependencyPropertyDescriptor.FromProperty(ColorField.ValueProperty, typeof(ColorField));
        foreach (var (slot, label) in Themes.Slots)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var name = new TextBlock { Text = label, Width = 130, VerticalAlignment = VerticalAlignment.Center, FontSize = 13.5 };
            DockPanel.SetDock(name, Dock.Left);
            row.Children.Add(name);

            var pick = new Button { Content = "Seç…", Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Tag = slot };
            pick.Click += ThemePick_Click;
            DockPanel.SetDock(pick, Dock.Right);
            row.Children.Add(pick);

            var field = new ColorField { Tag = slot };
            changed.AddValueChanged(field, (_, _) => ThemeField_Changed(field));
            _themeFields[slot] = field;
            row.Children.Add(field);
            ThemeColors.Children.Add(row);
        }
        RefreshThemePage();
    }

    private Button BuildThemeCard(ThemePalette t)
    {
        Brush Solid(string hex) { var b = new SolidColorBrush(ThemeManager.C(hex)); b.Freeze(); return b; }

        // Küçük pencere önizlemesi: kenar çubuğu, kartlar ve vurgu düğmesi temanın kendi renkleriyle.
        var mock = new Grid { Height = 92, ClipToBounds = true };
        mock.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        mock.ColumnDefinitions.Add(new ColumnDefinition());
        var sidebar = new Border { Background = Solid(t.Sidebar) };
        var nav = new StackPanel { Margin = new Thickness(8, 12, 8, 0) };
        nav.Children.Add(new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Solid(t.Accent), Margin = new Thickness(0, 0, 0, 6) });
        for (int i = 0; i < 3; i++)
            nav.Children.Add(new Border { Height = 5, CornerRadius = new CornerRadius(3), Background = Solid(t.Muted), Opacity = 0.5, Margin = new Thickness(0, 0, 6, 6) });
        sidebar.Child = nav;
        mock.Children.Add(sidebar);

        var body = new Border { Background = Solid(t.Bg), Padding = new Thickness(10) };
        Grid.SetColumn(body, 1);
        var bodyStack = new StackPanel();
        bodyStack.Children.Add(new Border { Height = 7, Width = 60, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(3), Background = Solid(t.Text) });
        var cards = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-3, 8, -3, 0) };
        for (int i = 0; i < 2; i++)
            cards.Children.Add(new Border
            {
                Height = 28, Margin = new Thickness(3), CornerRadius = new CornerRadius(6),
                Background = Solid(t.Surface), BorderBrush = Solid(t.Border), BorderThickness = new Thickness(1),
            });
        bodyStack.Children.Add(cards);
        var pill = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        pill.Children.Add(new Border { Width = 46, Height = 12, CornerRadius = new CornerRadius(6), Background = Solid(t.Accent) });
        pill.Children.Add(new Border { Width = 22, Height = 12, CornerRadius = new CornerRadius(6), Background = Solid(t.Accent2), Margin = new Thickness(5, 0, 0, 0) });
        bodyStack.Children.Add(pill);
        body.Child = bodyStack;
        mock.Children.Add(body);

        var frame = new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = mock };
        var content = new StackPanel();
        content.Children.Add(new Border { CornerRadius = new CornerRadius(10), Child = frame, BorderBrush = Solid(t.Border), BorderThickness = new Thickness(1) });
        var label = new DockPanel { Margin = new Thickness(2, 10, 2, 0) };
        var check = new TextBlock { Style = (Style)FindResource("Glyph"), Text = "", FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        check.SetResourceReference(TextBlock.ForegroundProperty, "ThemeAccent");
        DockPanel.SetDock(check, Dock.Right);
        label.Children.Add(check);
        label.Children.Add(new TextBlock { Text = t.Name, FontSize = 14, FontWeight = FontWeights.SemiBold });
        content.Children.Add(label);
        content.Children.Add(new TextBlock
        {
            Text = t.Light ? "Açık tema" : "Koyu tema", FontSize = 11.5, Margin = new Thickness(2, 1, 2, 0),
        });
        ((TextBlock)content.Children[2]).SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");

        var button = new Button
        {
            Style = (Style)FindResource("PressButton"), Width = 196, Margin = new Thickness(6), Padding = new Thickness(10),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = content, Tag = check, ToolTip = $"{t.Name} temasını uygula",
            BorderThickness = new Thickness(1.5),
        };
        Nav.SetRadius(button, new CornerRadius(14));
        button.SetResourceReference(BackgroundProperty, "ThemeSurface");
        button.Click += (_, _) => SelectThemePreset(t.Id);
        return button;
    }

    private void SelectThemePreset(string id)
    {
        var s = _c.Settings.Theme;
        if (s.Preset == id && s.Custom.Count == 0) return;
        // Yeni hazır tema kendi renk skalasıyla gelir; önceki temaya yapılan özel ayarlar silinir.
        s.Preset = id;
        s.Custom.Clear();
        ApplyThemeSettings();
    }

    private void ThemeReset_Click(object sender, RoutedEventArgs e)
    {
        _c.Settings.Theme.Custom.Clear();
        ApplyThemeSettings();
    }

    private void ThemeField_Changed(ColorField field)
    {
        if (_themeSyncing || field.Tag is not string slot) return;
        var hex = Themes.Normalize(field.Value);
        if (hex is null) return; // yazılırken yarım kod: bekle
        var s = _c.Settings.Theme;
        if (string.Equals(Themes.Preset(s.Preset).Get(slot), hex, StringComparison.OrdinalIgnoreCase)) s.Custom.Remove(slot);
        else s.Custom[slot] = hex;
        ApplyThemeSettings(refreshFields: false);
    }

    private void ThemePick_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string slot }) return;
        var (r, g, b) = Themes.Rgb(ThemeManager.Current.Get(slot));
        using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true, AnyColor = true, Color = System.Drawing.Color.FromArgb(r, g, b) };
        if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        _themeFields[slot].Value = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
    }

    private void ApplyThemeSettings(bool refreshFields = true)
    {
        ThemeManager.Apply(Themes.Resolve(_c.Settings.Theme));
        _c.SaveSettings();
        if (refreshFields) RefreshThemePage();
        else RefreshThemeCards();
        RefreshHome();
    }

    private void RefreshThemePage()
    {
        if (_themeFields.Count == 0) return;
        var p = ThemeManager.Current;
        _themeSyncing = true;
        try
        {
            foreach (var (slot, field) in _themeFields) field.Value = p.Get(slot);
        }
        finally { _themeSyncing = false; }
        RefreshThemeCards();
    }

    private void RefreshThemeCards()
    {
        var s = _c.Settings.Theme;
        foreach (var (id, card) in _themeCards)
        {
            bool on = id == Themes.Preset(s.Preset).Id;
            card.SetResourceReference(BorderBrushProperty, on ? "ThemeAccent" : "ThemeBorder");
            if (card.Tag is UIElement check) check.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }
        ThemeCustomNote.Text = s.Custom.Count == 0
            ? "Seçili temanın renk skalası. Kutuya renk kodu yaz, hazır renklerden birine tıkla ya da “Seç…” ile istediğin rengi seç; değişiklik hemen uygulanır."
            : $"{s.Custom.Count} renk değiştirildi. “Varsayılana dön” ile {Themes.Preset(s.Preset).Name} temasının kendi renklerine dönebilirsin.";
    }
}
