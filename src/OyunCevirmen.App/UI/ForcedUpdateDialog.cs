using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OyunCevirmen.App.Services;

namespace OyunCevirmen.App.UI;

/// <summary>
/// Zorunlu güncelleme: kullanılan sürüm en yenisinin 3 ya da daha çok sürüm gerisindeyse ekranın ortasında açılır,
/// arkasını karartır ve kapatılamaz (Esc, Alt+F4 işlemez). Kullanıcı ya güncelleyip devam eder ya da uygulamayı kapatır.
/// </summary>
public sealed class ForcedUpdateDialog : Window
{
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");

    private readonly AppController? _c;
    private readonly Button _update;
    private readonly Button _quit;
    private readonly Border _bar;
    private readonly Border _track;
    private readonly TextBlock _status;
    private bool _allowClose;
    private bool _working;

    /// <param name="c">Uygulama denetleyicisi; null ise yalnız görünüm (ekran görüntüsü testi).</param>
    /// <param name="quit">"Uygulamayı kapat" düğmesi.</param>
    public ForcedUpdateDialog(AppController? c, string current, string latest, int behind, Action? quit)
    {
        _c = c;
        latest = latest.TrimStart('v', 'V');
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = true;
        Topmost = true;
        Title = "Oyun Çevirmen · Güncelleme gerekli";
        Background = new SolidColorBrush(Color.FromArgb(0xC8, 0x03, 0x05, 0x08));
        WindowStartupLocation = WindowStartupLocation.Manual;
        // Ana ekranın tamamını kaplar; kart tam ortadadır.
        (Left, Top, Width, Height) = (SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var screen = SystemParameters.WorkArea;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        SetResourceReference(ForegroundProperty, "ThemeText");

        var icon = new TextBlock { FontFamily = Icons, FontSize = 26, Text = "", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "ThemeOnAccent");
        var chip = new Border { Width = 60, Height = 60, CornerRadius = new CornerRadius(18), Child = icon, HorizontalAlignment = HorizontalAlignment.Center };
        chip.SetResourceReference(Border.BackgroundProperty, "ThemeAccentGradient");
        var ring = new Border { Width = 60, Height = 60, CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5) };
        ring.SetResourceReference(Border.BorderBrushProperty, "ThemeAccent");
        var ringScale = new ScaleTransform(1, 1);
        ring.RenderTransform = ringScale;
        var badge = new Grid { Children = { ring, chip }, Margin = new Thickness(0, 0, 0, 16) };

        var tag = new TextBlock { Text = "GÜNCELLEME ZORUNLU", FontSize = 11.5, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
        tag.SetResourceReference(TextBlock.ForegroundProperty, "ThemeAccentText");
        var title = new TextBlock { FontFamily = Display, FontSize = 24, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Text = "Devam etmek için güncellemen gerekiyor" };
        var body = new TextBlock
        {
            FontSize = 13.5, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 8, 0, 0),
            Text = $"Kullandığın sürüm en yeni sürümün {Math.Max(behind, 3)} sürüm gerisinde kaldı. Eski sürümle çeviri yapılamaz; " +
                   "güncelleme birkaç saniye sürer ve uygulama kendiliğinden yeniden açılır.",
        };
        body.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");

        var versions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0) };
        versions.Children.Add(VersionPill("Şu anki sürüm", current, accent: false));
        var arrow = new TextBlock { FontFamily = Icons, Text = "", FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 14, 0) };
        arrow.SetResourceReference(TextBlock.ForegroundProperty, "ThemeAccentText");
        versions.Children.Add(arrow);
        versions.Children.Add(VersionPill("Yeni sürüm", latest.Length > 0 ? latest : "—", accent: true));

        var perks = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
        perks.Children.Add(Perk("", "Ayarların, girişin ve hazır yamaların korunur."));
        perks.Children.Add(Perk("", "Yeni özellikler ve düzeltmeler gelir, hazır yamalar uyumlu çalışır."));
        perks.Children.Add(Perk("", "Uygulama güncellendikten sonra kaldığın yerden açılır."));

        _track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 20, 0, 0), Visibility = Visibility.Collapsed };
        _track.SetResourceReference(Border.BackgroundProperty, "ThemeSurface");
        _bar = new Border { Height = 8, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        _bar.SetResourceReference(Border.BackgroundProperty, "ThemeAccentGradient");
        _track.Child = _bar;
        _status = new TextBlock { FontSize = 12.5, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        _status.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");

        _quit = Pill("Uygulamayı kapat", primary: false);
        _quit.Click += (_, _) => { _allowClose = true; Close(); quit?.Invoke(); };
        _update = Pill("Şimdi güncelle", primary: true);
        _update.Margin = new Thickness(10, 0, 0, 0);
        _update.MinWidth = 180;
        _update.Click += async (_, _) => await UpdateAsync();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 0), Children = { _quit, _update } };

        var card = new Border
        {
            Width = 540, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            CornerRadius = new CornerRadius(22), BorderThickness = new Thickness(1), Padding = new Thickness(30, 28, 30, 24),
            Child = new StackPanel { Children = { badge, tag, title, body, versions, perks, _track, _status, buttons } },
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 60, ShadowDepth = 16, Opacity = 0.6, Color = Colors.Black },
        };
        card.SetResourceReference(Border.BackgroundProperty, "ThemeBg");
        card.SetResourceReference(Border.BorderBrushProperty, "ThemeBorder");
        card.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = new ScaleTransform(0.92, 0.92);
        card.RenderTransform = scale;
        card.Opacity = 0;

        var canvas = new Canvas { Children = { card } };
        Content = canvas;
        Loaded += (_, _) =>
        {
            // Kart ana ekranın çalışma alanının tam ortasına konur.
            card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(card, screen.Left - Left + (screen.Width - card.DesiredSize.Width) / 2);
            Canvas.SetTop(card, screen.Top - Top + Math.Max(0, (screen.Height - card.DesiredSize.Height) / 2));
            var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
            // Simgenin çevresinde yavaşça büyüyüp sönen halka.
            var grow = new DoubleAnimation(1, 1.45, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            ringScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            ringScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            ring.BeginAnimation(OpacityProperty, new DoubleAnimation(0.9, 0, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = RepeatBehavior.Forever });
            _update.Focus();
        };
        if (_c is not null) _c.Updater.Changed += OnUpdaterChanged;
        Closed += (_, _) => { if (_c is not null) _c.Updater.Changed -= OnUpdaterChanged; };
        Closing += (_, e) => { if (!_allowClose) e.Cancel = true; };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape || (e.Key == Key.System && e.SystemKey == Key.F4)) e.Handled = true; };
    }

    /// <summary>Yalnız ekran görüntüsü testi için: indirme sürüyormuş gibi gösterir.</summary>
    internal void PreviewProgress(int percent)
    {
        _working = true;
        _update.IsEnabled = false;
        _update.Content = "İndiriliyor…";
        ShowProgress(percent);
    }

    private async Task UpdateAsync()
    {
        if (_working || _c is null) return;
        _working = true;
        _update.IsEnabled = false;
        _update.Content = "İndiriliyor…";
        ShowProgress(_c.Updater.DownloadProgress ?? 0);
        var error = await _c.ForceUpdateAsync();
        if (error is null)
        {
            _status.Text = "Kuruluyor, uygulama birkaç saniye içinde yeniden açılacak…";
            SetBar(100);
            return;
        }
        _working = false;
        _update.IsEnabled = true;
        _update.Content = "Tekrar dene";
        _status.Text = error;
        _status.Foreground = new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71));
    }

    private void OnUpdaterChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (!_working || _c is null) return;
        if (_c.Updater.DownloadProgress is int p) ShowProgress(p);
        else if (_c.Updater.UpdateReady) { SetBar(100); _status.Text = "İndirildi, kuruluyor…"; }
    });

    private void ShowProgress(int percent)
    {
        _track.Visibility = Visibility.Visible;
        _status.Visibility = Visibility.Visible;
        _status.ClearValue(TextBlock.ForegroundProperty);
        _status.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
        _status.Text = $"Yeni sürüm indiriliyor… %{percent}";
        SetBar(percent);
    }

    private void SetBar(int percent)
    {
        _track.UpdateLayout();
        double w = Math.Max(0, _track.ActualWidth > 0 ? _track.ActualWidth : 478) * Math.Clamp(percent, 0, 100) / 100.0;
        _bar.BeginAnimation(WidthProperty, new DoubleAnimation(w, TimeSpan.FromMilliseconds(250)));
    }

    private static UIElement VersionPill(string label, string version, bool accent)
    {
        var l = new TextBlock { Text = label, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
        l.SetResourceReference(TextBlock.ForegroundProperty, accent ? "ThemeOnAccent" : "ThemeMuted");
        var v = new TextBlock { Text = version, FontFamily = Display, FontSize = 18, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center };
        if (accent) v.SetResourceReference(TextBlock.ForegroundProperty, "ThemeOnAccent");
        var b = new Border { MinWidth = 130, Padding = new Thickness(16, 8, 16, 9), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(accent ? 0 : 1), Child = new StackPanel { Children = { l, v } } };
        if (accent) b.SetResourceReference(Border.BackgroundProperty, "ThemeAccentGradient");
        else
        {
            b.SetResourceReference(Border.BackgroundProperty, "ThemeSurface");
            b.SetResourceReference(Border.BorderBrushProperty, "ThemeBorder");
            v.TextDecorations = TextDecorations.Strikethrough;
        }
        return b;
    }

    private static UIElement Perk(string glyph, string text)
    {
        var icon = new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 14, Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "ThemeAccentText");
        var t = new TextBlock { Text = text, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(icon, Dock.Left);
        var row = new Border
        {
            Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 6), CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1),
            Child = new DockPanel { Children = { icon, t } },
        };
        row.SetResourceReference(Border.BackgroundProperty, "ThemeSurface");
        row.SetResourceReference(Border.BorderBrushProperty, "ThemeBorder");
        return row;
    }

    private static Button Pill(string text, bool primary)
    {
        var b = new Button
        {
            Content = text, MinWidth = 130, Padding = new Thickness(18, 10, 18, 10), Cursor = Cursors.Hand,
            Template = HowItWorksWindow.PillTemplate(12), BorderThickness = new Thickness(primary ? 0 : 1), FontWeight = primary ? FontWeights.Bold : FontWeights.SemiBold,
        };
        if (primary)
        {
            b.SetResourceReference(BackgroundProperty, "ThemeAccentGradient");
            b.SetResourceReference(ForegroundProperty, "ThemeOnAccent");
        }
        else
        {
            b.SetResourceReference(BackgroundProperty, "ThemeSurface");
            b.SetResourceReference(BorderBrushProperty, "ThemeBorder");
            b.SetResourceReference(ForegroundProperty, "ThemeText");
        }
        return b;
    }
}
