using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace OyunCevirmen.App.UI;

/// <summary>Yan menü ve düğmeler için ek özellikler (XAML'de ui:Nav.Icon, ui:Nav.Radius).</summary>
public static class Nav
{
    /// <summary>Segoe Fluent Icons simgesi (ör. "").</summary>
    public static readonly DependencyProperty IconProperty =
        DependencyProperty.RegisterAttached("Icon", typeof(string), typeof(Nav), new PropertyMetadata(""));

    public static string GetIcon(DependencyObject o) => (string)o.GetValue(IconProperty);
    public static void SetIcon(DependencyObject o, string value) => o.SetValue(IconProperty, value);

    /// <summary>
    /// Menü grubu ("ayarlar", "yardim"): gruptaki sayfalar sol menüde tek madde olarak görünür (grubun ilk sayfası),
    /// grup açıkken sayfalar içeriğin üstünde yatay alt menüde listelenir.
    /// </summary>
    public static readonly DependencyProperty GroupProperty =
        DependencyProperty.RegisterAttached("Group", typeof(string), typeof(Nav), new PropertyMetadata(null));

    public static string? GetGroup(DependencyObject o) => (string?)o.GetValue(GroupProperty);
    public static void SetGroup(DependencyObject o, string? value) => o.SetValue(GroupProperty, value);

    /// <summary>Alt menüdeki adı (verilmezse Header).</summary>
    public static readonly DependencyProperty LabelProperty =
        DependencyProperty.RegisterAttached("Label", typeof(string), typeof(Nav), new PropertyMetadata(null));

    public static string? GetLabel(DependencyObject o) => (string?)o.GetValue(LabelProperty);
    public static void SetLabel(DependencyObject o, string? value) => o.SetValue(LabelProperty, value);

    /// <summary>Özel düğme şablonlarında köşe yuvarlaklığı.</summary>
    public static readonly DependencyProperty RadiusProperty =
        DependencyProperty.RegisterAttached("Radius", typeof(CornerRadius), typeof(Nav), new PropertyMetadata(new CornerRadius(12)));

    public static CornerRadius GetRadius(DependencyObject o) => (CornerRadius)o.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject o, CornerRadius value) => o.SetValue(RadiusProperty, value);
}

/// <summary>
/// Sönümlü yay eğrisi (iOS/macOS geçişlerindeki gibi): hızlı başlar, hedefi çok az (~%4) aşıp yerine oturur.
/// </summary>
public sealed class SpringEase : EasingFunctionBase
{
    public SpringEase() => EasingMode = EasingMode.EaseIn; // EaseInCore'u olduğu gibi kullan.

    /// <summary>Sönüm oranı: 1'e yaklaştıkça aşma azalır.</summary>
    public double Damping { get; set; } = 0.72;

    /// <summary>Doğal frekans (süre boyunca): büyüdükçe daha çabuk oturur.</summary>
    public double Stiffness { get; set; } = 9;

    protected override double EaseInCore(double t)
    {
        double z = Damping, w = Stiffness;
        if (t >= 1) return 1;
        double wd = w * Math.Sqrt(1 - z * z);
        return 1 - Math.Exp(-z * w * t) * (Math.Cos(wd * t) + z * w / wd * Math.Sin(wd * t));
    }

    protected override Freezable CreateInstanceCore() => new SpringEase { Damping = Damping, Stiffness = Stiffness };
}

/// <summary>CSS cubic-bezier(x1, y1, x2, y2) eğrisi (Apple geçişlerinde kullanılan biçim).</summary>
public sealed class BezierEase : EasingFunctionBase
{
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }

    public BezierEase() { EasingMode = EasingMode.EaseIn; }
    public BezierEase(double x1, double y1, double x2, double y2) : this() { X1 = x1; Y1 = y1; X2 = x2; Y2 = y2; }

    private static double Bez(double t, double a, double b) => 3 * a * t * (1 - t) * (1 - t) + 3 * b * t * t * (1 - t) + t * t * t;

    protected override double EaseInCore(double x)
    {
        if (x <= 0) return 0;
        if (x >= 1) return 1;
        // x'e karşılık gelen t'yi ikiye bölerek bul, sonra y'yi hesapla.
        double lo = 0, hi = 1, t = x;
        for (int i = 0; i < 24; i++)
        {
            t = (lo + hi) / 2;
            if (Bez(t, X1, X2) < x) lo = t; else hi = t;
        }
        return Bez(t, Y1, Y2);
    }

    protected override Freezable CreateInstanceCore() => new BezierEase(X1, Y1, X2, Y2);
}

/// <summary>Sayfa geçişi ve kayan menü vurgusu animasyonları.</summary>
public static class Motion
{
    private static readonly SpringEase Spring = new();
    private static readonly CubicEase EaseOut = new() { EasingMode = EasingMode.EaseOut };
    /// <summary>iOS/macOS sayfa eğrisi.</summary>
    public static readonly BezierEase Apple = new(0.32, 0.72, 0, 1);

    /// <summary>
    /// Apple tarzı sayfa geçişi: yeni sayfa menüdeki yöne göre (aşağıdaki sekme alttan, yukarıdaki üstten) hafif bulanık
    /// ve biraz küçük gelir; iOS eğrisiyle (0.32, 0.72, 0, 1) netleşip yerine oturur.
    /// </summary>
    public static void PageIn(FrameworkElement host, int direction = 1)
    {
        if (host.RenderTransform is not TransformGroup)
        {
            host.RenderTransformOrigin = new Point(0.5, 0.5);
            host.RenderTransform = new TransformGroup { Children = { new ScaleTransform(1, 1), new TranslateTransform() } };
        }
        var group = (TransformGroup)host.RenderTransform;
        var scale = (ScaleTransform)group.Children[0];
        var move = (TranslateTransform)group.Children[1];
        var dur = TimeSpan.FromMilliseconds(460);

        host.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240)) { EasingFunction = Apple });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(22 * Math.Sign(direction == 0 ? 1 : direction), 0, dur) { EasingFunction = Apple });
        var grow = new DoubleAnimation(0.975, 1, dur) { EasingFunction = Apple };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);

        // Bulanıklık yalnız geçiş sırasında: bitince kaldırılır ki yazılar keskin kalsın.
        var blur = new System.Windows.Media.Effects.BlurEffect { Radius = 10, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
        host.Effect = blur;
        var unblur = new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(300)) { EasingFunction = Apple };
        unblur.Completed += (_, _) => { if (ReferenceEquals(host.Effect, blur)) host.Effect = null; };
        blur.BeginAnimation(System.Windows.Media.Effects.BlurEffect.RadiusProperty, unblur);
    }

    /// <summary>Menüdeki seçim vurgusunu seçili öğenin üstüne kaydırır.</summary>
    public static void MoveIndicator(FrameworkElement indicator, FrameworkElement host, FrameworkElement? item, bool animate)
    {
        if (item is null || !item.IsLoaded || item.ActualHeight <= 0) return;
        double top = item.TranslatePoint(new Point(0, 0), host).Y;
        double height = item.ActualHeight;
        indicator.Visibility = Visibility.Visible;
        if (!animate)
        {
            indicator.BeginAnimation(Canvas.TopProperty, null);
            indicator.BeginAnimation(FrameworkElement.HeightProperty, null);
            Canvas.SetTop(indicator, top);
            indicator.Height = height;
            return;
        }
        var d = TimeSpan.FromMilliseconds(520);
        indicator.BeginAnimation(Canvas.TopProperty, new DoubleAnimation(top, d) { EasingFunction = Spring });
        indicator.BeginAnimation(FrameworkElement.HeightProperty, new DoubleAnimation(height, d) { EasingFunction = Spring });
    }
}
