using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.UI;

/// <summary>
/// Algılanan oyunun hazır yaması yoksa: "Havuza katkı vermek ister misin?" Oyunun adı algılanan adla dolu gelir,
/// kullanıcı düzeltebilir. Onaylarsa bu oyunda çevrilen yeni satırlar (yalnız İngilizce metin) o adla topluluk
/// havuzuna gider; her gece çevrilip oyunun hazır yamasına eklenir.
/// </summary>
public sealed class PoolInviteDialog : Window
{
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");

    private readonly TextBox _name;
    private readonly TextBlock _error;

    /// <summary>Onaylanan oyun adı; kullanıcı istemediyse null.</summary>
    public string? ConfirmedTitle { get; private set; }

    public PoolInviteDialog(Window? owner, string detectedTitle)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = owner is null;
        Topmost = owner is null;
        Title = "Hazır yamaya katkı";
        Background = new SolidColorBrush(Color.FromArgb(0xB4, 0x04, 0x06, 0x08));
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (owner is not null && owner.IsVisible && owner.WindowState != WindowState.Maximized)
        {
            Owner = owner;
            (Left, Top, Width, Height) = (owner.Left, owner.Top, owner.ActualWidth, owner.ActualHeight);
        }
        else
        {
            if (owner is { IsVisible: true }) Owner = owner;
            var wa = SystemParameters.WorkArea;
            (Left, Top, Width, Height) = (wa.Left, wa.Top, wa.Width, wa.Height);
        }
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        SetResourceReference(ForegroundProperty, "ThemeText");

        var icon = new TextBlock { FontFamily = Icons, FontSize = 22, Text = "", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "ThemeAccentText");
        var chip = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(14), Child = icon, VerticalAlignment = VerticalAlignment.Top };
        chip.SetResourceReference(Border.BackgroundProperty, "ThemeAccent22");

        var title = new TextBlock { FontFamily = Display, FontSize = 21, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Text = "Bu oyunun hazır yaması henüz yok" };
        var body = new TextBlock
        {
            FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
            Text = "Bu oyunu hazır yama listesine birlikte ekleyelim. Sen oynarken çevrilen diyaloglar topluluk havuzuna gider, " +
                   "her gece özenle çevrilip bu oyunun hazır yamasına eklenir.",
        };
        body.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");

        var head = new DockPanel();
        DockPanel.SetDock(chip, Dock.Left);
        head.Children.Add(chip);
        head.Children.Add(new StackPanel { Margin = new Thickness(14, 0, 0, 0), Children = { title, body } });

        var perks = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        perks.Children.Add(Perk("", "Ertesi gün aynı oyunu açtığında", "Diyaloglar hazır yamadan, beklemeden ve %100 doğru Türkçeyle gelir."));
        perks.Children.Add(Perk("", "Topluluğa katkıda bulunursun", "Bu oyunu oynayan herkes senin sayende Türkçe altyazıyla oynar."));
        perks.Children.Add(Perk("", "Yalnız oyunun İngilizce yazıları gider", "Ekran görüntüsü, ses ya da kişisel bilgi gönderilmez."));

        var label = new TextBlock { Text = "Oyunun adı", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 6) };
        _name = new TextBox { Text = detectedTitle, MaxLength = 80, FontSize = 14, Padding = new Thickness(10, 8, 10, 8), BorderThickness = new Thickness(1) };
        _name.SetResourceReference(BackgroundProperty, "ThemeSurface");
        _name.SetResourceReference(ForegroundProperty, "ThemeText");
        _name.SetResourceReference(BorderBrushProperty, "ThemeBorder");
        _name.SetResourceReference(TextBox.CaretBrushProperty, "ThemeText");
        _name.KeyDown += (_, e) => { if (e.Key == Key.Enter) Confirm(); };
        var hint = new TextBlock { Text = detectedTitle.Length > 0 ? "Algılanan ad yazıldı. Eksik ya da yanlışsa düzelt (ör. Call of Duty: Black Ops 7)."
                                                                 : "Oyun otomatik tanınamadı. Oynadığın oyunun adını eksiksiz yaz (ör. Call of Duty: Black Ops 7).", FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
        _error = new TextBlock { FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0xF8, 0x71, 0x71)), Margin = new Thickness(0, 5, 0, 0), Visibility = Visibility.Collapsed };

        var later = Pill("Şimdi değil", primary: false);
        later.Click += (_, _) => Close();
        var ok = Pill("Onayla ve paylaş", primary: true);
        ok.Margin = new Thickness(10, 0, 0, 0);
        ok.Click += (_, _) => Confirm();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0), Children = { later, ok } };

        var card = new Border
        {
            Width = 520, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), Padding = new Thickness(24, 22, 24, 20),
            Child = new StackPanel { Children = { head, perks, label, _name, hint, _error, buttons } },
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
            if (detectedTitle.Length > 0) ok.Focus();
            else _name.Focus();
        };

        Content = new Grid { Children = { card } };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void Confirm()
    {
        var name = _name.Text.Trim();
        if (name.Length < 3 || GameIdentity.Slug(name) is null)
        {
            _error.Text = "Oyunun adını eksiksiz yaz (en az 3 harf).";
            _error.Visibility = Visibility.Visible;
            _name.Focus();
            return;
        }
        ConfirmedTitle = name;
        Close();
    }

    private static UIElement Perk(string glyph, string head, string text)
    {
        var icon = new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 15, Margin = new Thickness(0, 2, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "ThemeAccentText");
        var sub = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
        DockPanel.SetDock(icon, Dock.Left);
        var row = new Border
        {
            Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 6), CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1),
            Child = new DockPanel { Children = { icon, new StackPanel { Children = { new TextBlock { Text = head, FontWeight = FontWeights.SemiBold }, sub } } } },
        };
        row.SetResourceReference(Border.BackgroundProperty, "ThemeSurface");
        row.SetResourceReference(Border.BorderBrushProperty, "ThemeBorder");
        return row;
    }

    private static Button Pill(string text, bool primary)
    {
        var b = new Button
        {
            Content = text, MinWidth = 110, Padding = new Thickness(18, 9, 18, 9), Cursor = Cursors.Hand,
            Template = HowItWorksWindow.PillTemplate(11), BorderThickness = new Thickness(primary ? 0 : 1), FontWeight = primary ? FontWeights.Bold : FontWeights.SemiBold,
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
