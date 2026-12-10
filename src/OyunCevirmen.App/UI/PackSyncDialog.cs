using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OyunCevirmen.App.Services;

namespace OyunCevirmen.App.UI;

/// <summary>
/// "Hazır Yamaları Güncelle" penceresi: ana pencerenin üstünü karartır, ortada yama deposunun denetlenmesini ve
/// inen yamaları gösterir; bitince yeni, güncellenen ve kaldırılan yamaları listeler. Renkler etkin temadan gelir.
/// </summary>
public sealed class PackSyncDialog : Window
{
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");

    private readonly AppController _c;
    private readonly TextBlock _icon = new() { FontFamily = Icons, FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Text = "" };
    private readonly TextBlock _title = new() { FontFamily = Display, FontSize = 21, FontWeight = FontWeights.Bold, Text = "Hazır yamalar denetleniyor" };
    private readonly TextBlock _status = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), Text = "Yama listesi okunuyor…" };
    private readonly ProgressBar _bar = new() { Height = 5, Margin = new Thickness(0, 18, 0, 0), Minimum = 0, Maximum = 100, IsIndeterminate = true, BorderThickness = new Thickness(0) };
    private readonly StackPanel _list = new() { Margin = new Thickness(0, 14, 0, 0) };
    private readonly Button _close;
    private bool _done;

    private PackSyncDialog(Window owner, AppController c)
    {
        _c = c;
        Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Title = "Hazır Yamaları Güncelle";
        Background = new SolidColorBrush(Color.FromArgb(0xB4, 0x04, 0x06, 0x08));
        WindowStartupLocation = WindowStartupLocation.Manual;
        // Ana pencerenin tamamını kaplar; kart ortada durur.
        if (owner.WindowState == WindowState.Maximized)
        {
            var wa = SystemParameters.WorkArea;
            (Left, Top, Width, Height) = (wa.Left, wa.Top, wa.Width, wa.Height);
        }
        else (Left, Top, Width, Height) = (owner.Left, owner.Top, owner.ActualWidth, owner.ActualHeight);
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        SetResourceReference(ForegroundProperty, "ThemeText");
        _status.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
        _icon.SetResourceReference(TextBlock.ForegroundProperty, "ThemeAccentText");
        _bar.SetResourceReference(ForegroundProperty, "ThemeAccent");
        _bar.SetResourceReference(BackgroundProperty, "ThemeAccent22");

        var chip = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(14), Child = _icon, VerticalAlignment = VerticalAlignment.Top };
        chip.SetResourceReference(Border.BackgroundProperty, "ThemeAccent22");
        // Denetlenirken simge yavaşça döner.
        _icon.RenderTransformOrigin = new Point(0.5, 0.5);
        _icon.RenderTransform = new RotateTransform();
        _icon.RenderTransform.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.6)) { RepeatBehavior = RepeatBehavior.Forever });

        _close = new Button { Content = "Kapat", MinWidth = 110, Padding = new Thickness(18, 9, 18, 9), Margin = new Thickness(0, 20, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, IsEnabled = false, Cursor = Cursors.Hand };
        _close.Template = HowItWorksWindow.PillTemplate(11);
        _close.BorderThickness = new Thickness(0);
        _close.FontWeight = FontWeights.Bold;
        _close.SetResourceReference(BackgroundProperty, "ThemeAccentGradient");
        _close.SetResourceReference(ForegroundProperty, "ThemeOnAccent");
        _close.Click += (_, _) => Close();

        var head = new DockPanel();
        DockPanel.SetDock(chip, Dock.Left);
        head.Children.Add(chip);
        head.Children.Add(new StackPanel { Margin = new Thickness(14, 0, 0, 0), Children = { _title, _status } });

        var card = new Border
        {
            Width = 480, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), Padding = new Thickness(24, 22, 24, 20),
            Child = new StackPanel { Children = { head, _bar, _list, _close } },
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 50, ShadowDepth = 14, Opacity = 0.55, Color = Colors.Black },
        };
        card.SetResourceReference(Border.BackgroundProperty, "ThemeBg");
        card.SetResourceReference(Border.BorderBrushProperty, "ThemeBorder");
        card.MouseLeftButtonDown += (_, e) => e.Handled = true;
        // Açılırken kart hafifçe büyüyerek belirir.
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
        };

        Content = new Grid { Children = { card } };
        MouseLeftButtonDown += (_, _) => { if (_done) Close(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape && _done) Close(); };
        _c.PackSyncChanged += OnProgress;
        Closed += (_, _) => _c.PackSyncChanged -= OnProgress;
    }

    /// <summary>Pencereyi açar ve eşitlemeyi başlatır (kendiliğinden eşitleme sürüyorsa onun bitmesini bekler).</summary>
    public static async Task<PackSyncResult?> RunAsync(Window owner, AppController c)
    {
        var dlg = new PackSyncDialog(owner, c);
        dlg.Show();
        PackSyncResult? r;
        if (c.Store.Busy)
        {
            while (c.Store.Busy) await Task.Delay(250);
            r = c.Store.LastResult;
        }
        else r = await c.SyncPacksAsync(manual: true);
        if (dlg.IsLoaded) dlg.ShowResult(r);
        return r;
    }

    private void OnProgress() => Dispatcher.InvokeAsync(() =>
    {
        if (_done || _c.PackSyncProgress is not { } p) return;
        _bar.IsIndeterminate = false;
        _bar.Value = p.Percent;
        _status.Text = $"İndiriliyor: {p.Title} · %{p.Percent}";
    });

    private void ShowResult(PackSyncResult? r)
    {
        _done = true;
        _icon.RenderTransform.BeginAnimation(RotateTransform.AngleProperty, null);
        ((RotateTransform)_icon.RenderTransform).Angle = 0;
        _bar.Visibility = Visibility.Collapsed;
        _close.IsEnabled = true;
        _close.Focus();
        int games = _c.AvailablePacks.Count(x => !x.IsPool);

        if (r is null || !r.Ok)
        {
            _icon.Text = "";
            _title.Text = "Yamalar denetlenemedi";
            _status.Text = (r?.Message ?? "Bilinmeyen hata.") + " Bağlantını kontrol edip yeniden dene; yamalar 3 saatte bir kendiliğinden de denetlenir.";
            return;
        }
        if (!r.Changed)
        {
            _icon.Text = "";
            _title.Text = "Tüm yamalar güncel";
            _status.Text = $"{games} oyunun hazır yaması bilgisayarında, en son halleriyle duruyor.";
            return;
        }
        _icon.Text = "";
        _title.Text = "Yamalar güncellendi";
        _status.Text = $"Kullandığın yama değiştiyse yenisi hemen yüklendi. Toplam {games} oyun yaması hazır.";
        AddGroup("", "Yeni yama", r.Added);
        AddGroup("", "Güncellendi", r.Updated);
        AddGroup("", "Kaldırıldı", r.Removed);
    }

    private void AddGroup(string glyph, string label, IReadOnlyList<string> items)
    {
        foreach (var name in items)
        {
            var icon = new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            icon.SetResourceReference(TextBlock.ForegroundProperty, "ThemeAccentText");
            var tag = new TextBlock { Text = label, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            tag.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
            DockPanel.SetDock(icon, Dock.Left);
            DockPanel.SetDock(tag, Dock.Right);
            var row = new Border
            {
                Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 6), CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1),
                Child = new DockPanel { Children = { icon, tag, new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center } } },
            };
            row.SetResourceReference(Border.BackgroundProperty, "ThemeSurface");
            row.SetResourceReference(Border.BorderBrushProperty, "ThemeBorder");
            _list.Children.Add(row);
        }
    }
}
