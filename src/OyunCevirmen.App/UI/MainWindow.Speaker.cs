using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OyunCevirmen.App.Overlay;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.UI;

/// <summary>Altyazı ayarlarındaki "Karakter Adı" kartı: adı göster, ad rengi kipi ve karakter başına renk.</summary>
public partial class MainWindow
{
    private bool _speakerLoading;

    private void SpeakerCard_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // Oyunda yeni karakterler görülmüş olabilir: sayfa her açıldığında liste yenilenir.
        if (e.NewValue is true) LoadSpeakerControls();
    }

    internal void LoadSpeakerControls()
    {
        var st = _c.Settings.Subtitle;
        _speakerLoading = true;
        try
        {
            SpeakerShow.IsChecked = st.ShowSpeaker;
            (st.SpeakerMode switch
            {
                SpeakerColorMode.SameAsText => SpeakerModeSame,
                SpeakerColorMode.Single => SpeakerModeSingle,
                SpeakerColorMode.WholeLine => SpeakerModeLine,
                _ => SpeakerModeChar,
            }).IsChecked = true;
        }
        finally { _speakerLoading = false; }
        RefreshSpeakerPanels();
    }

    private void RefreshSpeakerPanels()
    {
        var st = _c.Settings.Subtitle;
        SpeakerColorArea.Opacity = st.ShowSpeaker ? 1 : 0.45;
        SpeakerColorArea.IsEnabled = st.ShowSpeaker;
        SpeakerSinglePanel.Visibility = st.SpeakerMode == SpeakerColorMode.Single ? Visibility.Visible : Visibility.Collapsed;
        bool perChar = st.SpeakerMode is SpeakerColorMode.PerCharacter or SpeakerColorMode.WholeLine;
        SpeakerCharPanel.Visibility = perChar ? Visibility.Visible : Visibility.Collapsed;
        if (perChar) BuildSpeakerColorList();
    }

    private void BuildSpeakerColorList()
    {
        var st = _c.Settings.Subtitle;
        SpeakerColorList.Children.Clear();
        List<KeyValuePair<string, string>> items;
        lock (st.SpeakerColors) items = st.SpeakerColors.ToList();
        if (items.Count == 0)
        {
            SpeakerColorList.Children.Add(new TextBlock
            {
                Text = "Liste boş. Aşağıdan karakter ekleyin ya da hazır listeyi ekleyin; oyunda görülen karakterler de buraya eklenir.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.75,
            });
            SpeakerListHint.Text = "Yeni karakterlere sırayla renk verilir.";
            return;
        }
        SpeakerListHint.Text = "Seçtiğiniz renk kaydedilir; karakter oyunda her konuştuğunda bu renkte gelir. Yeni karakterlere boştaki renk verilir.";
        foreach (var (name, color) in items)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var label = new TextBlock
            {
                Text = name,
                Width = 120,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = name,
                Foreground = new SolidColorBrush(OverlayWindow.ParseColor(color, Colors.Gold)),
            };
            DockPanel.SetDock(label, Dock.Left);
            row.Children.Add(label);
            var remove = new Button
            {
                Content = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 11, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center },
                Width = 28, Height = 28, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(0),
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Template = BareButton,
                Cursor = System.Windows.Input.Cursors.Hand, ToolTip = $"{name} listeden çıkar", VerticalAlignment = VerticalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            string gone = name;
            remove.Click += (_, _) =>
            {
                SpeakerPalette.Remove(_c.Settings.Subtitle, gone);
                BuildSpeakerColorList();
                AnyChanged(this, new RoutedEventArgs());
            };
            var swatches = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(swatches, Dock.Left);
            foreach (var option in SpeakerPalette.Colors)
            {
                bool selected = string.Equals(option, color, StringComparison.OrdinalIgnoreCase);
                var dot = new Border
                {
                    Width = 22, Height = 22, CornerRadius = new CornerRadius(11),
                    Background = new SolidColorBrush(OverlayWindow.ParseColor(option, Colors.Gold)),
                };
                var ring = new Border
                {
                    Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Margin = new Thickness(2, 0, 2, 0),
                    BorderThickness = new Thickness(2),
                    BorderBrush = selected ? new SolidColorBrush(Color.FromRgb(0xF5, 0xB8, 0x3D)) : Brushes.Transparent,
                    Child = dot,
                };
                var button = new Button
                {
                    Content = ring, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                    Cursor = System.Windows.Input.Cursors.Hand, ToolTip = $"{name} bu renkte",
                    Template = BareButton,
                };
                string who = name, pick = option;
                button.Click += (_, _) =>
                {
                    SpeakerPalette.Set(_c.Settings.Subtitle, who, pick);
                    BuildSpeakerColorList();
                    AnyChanged(this, new RoutedEventArgs());
                };
                swatches.Children.Add(button);
            }
            row.Children.Add(swatches);
            remove.HorizontalAlignment = HorizontalAlignment.Left;
            row.Children.Add(remove);
            SpeakerColorList.Children.Add(row);
        }
    }

    /// <summary>Yalnız içeriği çizen düğme şablonu (renk noktaları için).</summary>
    private static readonly ControlTemplate BareButton = MakeBareButton();

    private static ControlTemplate MakeBareButton()
    {
        var t = new ControlTemplate(typeof(Button));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        t.VisualTree = presenter;
        t.Seal();
        return t;
    }

    private void SpeakerOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_speakerLoading) return;
        // Bağlama değeri yazdıktan sonra kartı yenile.
        Dispatcher.BeginInvoke(RefreshSpeakerPanels);
    }

    private void SpeakerMode_Checked(object sender, RoutedEventArgs e)
    {
        if (_speakerLoading || sender is not RadioButton { Tag: string tag } || !Enum.TryParse<SpeakerColorMode>(tag, out var mode)) return;
        _c.Settings.Subtitle.SpeakerMode = mode;
        RefreshSpeakerPanels();
        AnyChanged(this, new RoutedEventArgs());
    }

    private void SpeakerAdd_Click(object sender, RoutedEventArgs e)
    {
        var name = SpeakerNewName.Text.Trim().TrimEnd(':').Trim();
        if (name.Length == 0 || name.Length > 32) return;
        SpeakerPalette.ColorFor(_c.Settings.Subtitle, name);
        SpeakerNewName.Text = "";
        BuildSpeakerColorList();
        AnyChanged(this, new RoutedEventArgs());
    }

    private void SpeakerNewName_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        e.Handled = true;
        SpeakerAdd_Click(sender, e);
    }

    private void SpeakerDefaults_Click(object sender, RoutedEventArgs e)
    {
        var st = _c.Settings.Subtitle;
        foreach (var (name, color) in SpeakerPalette.Defaults())
            if (!st.SpeakerColors.ContainsKey(name)) SpeakerPalette.Set(st, name, color);
        BuildSpeakerColorList();
        AnyChanged(this, new RoutedEventArgs());
    }

    private void SpeakerClear_Click(object sender, RoutedEventArgs e)
    {
        var st = _c.Settings.Subtitle;
        lock (st.SpeakerColors) st.SpeakerColors.Clear();
        BuildSpeakerColorList();
        AnyChanged(this, new RoutedEventArgs());
    }
}
