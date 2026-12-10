using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace OyunCevirmen.App.UI;

/// <summary>
/// PS5 hesabını bu özellik gelmeden bağlamış kullanıcıya bir kez: "PS5'te açık oyun artık otomatik tanınıyor,
/// bir kez yeniden Sony girişi yap". Windows bildirimi oyun/odak modunda susturulabildiği için uyarı uygulamanın
/// içinde, ana pencerenin üstünde tema renkleriyle gösterilir.
/// </summary>
public sealed class PsnReloginDialog : Window
{
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");

    /// <summary>Kullanıcı "Şimdi giriş yap" dedi.</summary>
    public bool LoginNow { get; private set; }

    public PsnReloginDialog(Window owner)
    {
        Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Title = "Otomatik oyun tanıma";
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

        var icon = new TextBlock { FontFamily = Icons, FontSize = 22, Text = "", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "ThemeAccentText");
        var chip = new Border { Width = 48, Height = 48, CornerRadius = new CornerRadius(14), Child = icon, VerticalAlignment = VerticalAlignment.Top };
        chip.SetResourceReference(Border.BackgroundProperty, "ThemeAccent22");

        var title = new TextBlock { FontFamily = Display, FontSize = 21, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Text = "PS5'te açık oyun artık kendiliğinden tanınıyor" };
        var body = new TextBlock
        {
            FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
            Text = "Oyunu değiştirdiğinde doğru hazır yama kendiliğinden seçilir. PS5 hesabın bu özellik gelmeden bağlandığı için " +
                   "bir kez yeniden Sony girişi gerekiyor; PS5 eşleştirmen olduğu gibi kalır, şifren yine yalnız Sony'nin sayfasına yazılır.",
        };
        body.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");

        var head = new DockPanel();
        DockPanel.SetDock(chip, Dock.Left);
        head.Children.Add(chip);
        head.Children.Add(new StackPanel { Margin = new Thickness(14, 0, 0, 0), Children = { title, body } });

        var later = Pill("Sonra", primary: false);
        later.Click += (_, _) => Close();
        var now = Pill("Şimdi giriş yap", primary: true);
        now.Margin = new Thickness(10, 0, 0, 0);
        now.Click += (_, _) => { LoginNow = true; Close(); };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0), Children = { later, now } };

        var card = new Border
        {
            Width = 500, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), Padding = new Thickness(24, 22, 24, 20),
            Child = new StackPanel { Children = { head, buttons } },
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
            now.Focus();
        };

        Content = new Grid { Children = { card } };
        MouseLeftButtonDown += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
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
