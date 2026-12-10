using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace OyunCevirmen.App.UI;

/// <summary>
/// PSN girişi başarılı: mavi ışık halkaları içinde çizilen onay işareti, etrafa saçılan parçacıklar ve hesap adı.
/// Birkaç saniye sonra kendiliğinden kapanır; tıklayınca ya da Esc ile hemen kapanır.
/// </summary>
public sealed class PsnSuccessDialog : Window
{
    private static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");
    private static readonly Color Blue = Color.FromRgb(0x3B, 0x82, 0xF6);
    private static readonly Color Sky = Color.FromRgb(0x93, 0xC5, 0xFD);

    public static void Show(Window owner, string onlineId)
    {
        try { new PsnSuccessDialog(owner, onlineId).ShowDialog(); }
        catch (Exception e) { Services.Log.Error("PSN başarı penceresi", e); }
    }

    public PsnSuccessDialog(Window? owner, string onlineId, bool autoClose = true)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Title = "PSN hesabı bağlandı";
        Background = new SolidColorBrush(Color.FromArgb(0xB4, 0x04, 0x06, 0x08));
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (owner is { IsVisible: true } && owner.WindowState != WindowState.Maximized)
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

        // Onay rozeti: genişleyip sönen iki halka, parlayan daire ve kendini çizen onay işareti.
        var badge = new Grid { Width = 150, Height = 150, HorizontalAlignment = HorizontalAlignment.Center };
        var rings = new[] { Ring(), Ring() };
        foreach (var r in rings) badge.Children.Add(r);
        var circle = new Ellipse
        {
            Width = 92, Height = 92,
            Fill = new LinearGradientBrush(Color.FromRgb(0x60, 0xA5, 0xFA), Color.FromRgb(0x1D, 0x4E, 0xD8), 45),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 0, Opacity = 0.9, Color = Blue },
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0, 0),
        };
        badge.Children.Add(circle);
        var check = new Path
        {
            Data = Geometry.Parse("M 0,22 L 16,38 L 46,6"), Stroke = Brushes.White, StrokeThickness = 7,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            Width = 46, Height = 44, Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 4, 0, 0), StrokeDashArray = new DoubleCollection { 12, 12 }, StrokeDashOffset = 12,
        };
        badge.Children.Add(check);
        var sparks = new Canvas { Width = 150, Height = 150, IsHitTestVisible = false };
        badge.Children.Add(sparks);

        var title = new TextBlock { Text = "PSN hesabın bağlandı!", FontFamily = Display, FontSize = 26, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
        var idChip = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(14, 6, 14, 6), CornerRadius = new CornerRadius(20),
            Background = new SolidColorBrush(Color.FromArgb(0x33, 0x25, 0x63, 0xEB)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x77, 0x60, 0xA5, 0xFA)), BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14, Foreground = new SolidColorBrush(Sky), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = onlineId.Length > 0 ? onlineId : "PlayStation Network", FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(8, 0, 0, 0), Foreground = new SolidColorBrush(Color.FromRgb(0xDB, 0xEA, 0xFE)) },
                },
            },
        };
        var body = new TextBlock
        {
            Text = "PS5'te açtığın oyun artık kendiliğinden tanınacak ve o oyunun hazır yaması otomatik seçilecek.",
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontSize = 13.5, Margin = new Thickness(0, 14, 0, 0), MaxWidth = 380,
        };
        body.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
        var ok = new Button
        {
            Content = "Harika", MinWidth = 140, Padding = new Thickness(18, 10, 18, 10), Margin = new Thickness(0, 22, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
            Cursor = Cursors.Hand, BorderThickness = new Thickness(0), FontWeight = FontWeights.Bold, Foreground = Brushes.White,
            Background = new LinearGradientBrush(Color.FromRgb(0x3B, 0x82, 0xF6), Color.FromRgb(0x25, 0x63, 0xEB), 0),
            Template = HowItWorksWindow.PillTemplate(12),
        };
        ok.Click += (_, _) => Close();

        var card = new Border
        {
            Width = 460, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(24), BorderThickness = new Thickness(1), Padding = new Thickness(28, 20, 28, 24),
            Child = new StackPanel { Children = { badge, title, idChip, body, ok } },
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 60, ShadowDepth = 12, Opacity = 0.6, Color = Colors.Black },
            RenderTransformOrigin = new Point(0.5, 0.5),
        };
        card.SetResourceReference(Border.BackgroundProperty, "ThemeBg");
        card.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0x60, 0xA5, 0xFA));
        card.MouseLeftButtonDown += (_, e) => e.Handled = true;
        var cardScale = new ScaleTransform(0.9, 0.9);
        card.RenderTransform = cardScale;
        card.Opacity = 0;

        Content = new Grid { Children = { card } };
        MouseLeftButtonDown += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key is Key.Escape or Key.Enter) Close(); };

        Loaded += (_, _) =>
        {
            var back = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 };
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, Ms(320)) { EasingFunction = back });
            cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, Ms(320)) { EasingFunction = back });
            card.BeginAnimation(OpacityProperty, new DoubleAnimation(1, Ms(200)));

            var pop = new ElasticEase { EasingMode = EasingMode.EaseOut, Oscillations = 1, Springiness = 4 };
            var cs = (ScaleTransform)circle.RenderTransform;
            var grow = new DoubleAnimation(0, 1, Ms(650)) { BeginTime = Ms(150), EasingFunction = pop };
            cs.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            cs.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            // Onay işareti çizgi uzunluğu ~66 px; kesik çizgi kaydırılarak soldan sağa çizilir.
            check.StrokeDashArray = new DoubleCollection { 11, 11 };
            check.StrokeDashOffset = 11;
            check.BeginAnimation(Shape.StrokeDashOffsetProperty, new DoubleAnimation(11, 0, Ms(420)) { BeginTime = Ms(520), EasingFunction = ease });

            for (int i = 0; i < rings.Length; i++)
            {
                var r = rings[i];
                var st = (ScaleTransform)r.RenderTransform;
                var begin = Ms(450 + i * 380);
                var scale = new DoubleAnimation(0.6, 1.6, Ms(1400)) { BeginTime = begin, EasingFunction = ease, RepeatBehavior = new RepeatBehavior(2) };
                st.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, scale);
                r.BeginAnimation(OpacityProperty, new DoubleAnimation(0.9, 0, Ms(1400)) { BeginTime = begin, RepeatBehavior = new RepeatBehavior(2) });
            }
            Burst(sparks);

            if (autoClose)
            {
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
                timer.Tick += (_, _) => { timer.Stop(); if (IsVisible) Close(); };
                timer.Start();
            }
            ok.Focus();
        };
    }

    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    private static Ellipse Ring() => new()
    {
        Width = 92, Height = 92, Stroke = new SolidColorBrush(Sky), StrokeThickness = 2, Opacity = 0,
        RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.6, 0.6),
    };

    /// <summary>Rozetin merkezinden dışa saçılıp sönen küçük parçacıklar (PlayStation simge renkleri).</summary>
    private static void Burst(Canvas canvas)
    {
        var colors = new[] { Color.FromRgb(0x60, 0xA5, 0xFA), Color.FromRgb(0x34, 0xD3, 0x99), Color.FromRgb(0xF4, 0x72, 0xB6), Color.FromRgb(0xFB, 0xBF, 0x24), Colors.White };
        var rnd = new Random(7);
        for (int i = 0; i < 26; i++)
        {
            double angle = i * (Math.PI * 2 / 26) + rnd.NextDouble() * 0.2;
            double dist = 58 + rnd.NextDouble() * 34;
            double size = 4 + rnd.NextDouble() * 4;
            var dot = new Ellipse { Width = size, Height = size, Fill = new SolidColorBrush(colors[i % colors.Length]), Opacity = 0 };
            Canvas.SetLeft(dot, 75 - size / 2);
            Canvas.SetTop(dot, 75 - size / 2);
            var tt = new TranslateTransform();
            dot.RenderTransform = tt;
            canvas.Children.Add(dot);
            var begin = TimeSpan.FromMilliseconds(520 + rnd.Next(0, 120));
            var ease = new QuarticEase { EasingMode = EasingMode.EaseOut };
            tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, Math.Cos(angle) * dist, TimeSpan.FromMilliseconds(900)) { BeginTime = begin, EasingFunction = ease });
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, Math.Sin(angle) * dist, TimeSpan.FromMilliseconds(900)) { BeginTime = begin, EasingFunction = ease });
            var fade = new DoubleAnimationUsingKeyFrames { BeginTime = begin };
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(80))));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1000))));
            dot.BeginAnimation(OpacityProperty, fade);
        }
    }
}
