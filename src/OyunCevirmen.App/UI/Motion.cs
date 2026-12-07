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

/// <summary>Sayfa geçişi ve kayan menü vurgusu animasyonları.</summary>
public static class Motion
{
    private static readonly SpringEase Spring = new();
    private static readonly CubicEase EaseOut = new() { EasingMode = EasingMode.EaseOut };

    /// <summary>Yeni sayfa aşağıdan hafifçe süzülür, belirir ve yerine oturur.</summary>
    public static void PageIn(FrameworkElement host)
    {
        if (host.RenderTransform is not TransformGroup)
        {
            host.RenderTransformOrigin = new Point(0.5, 0);
            host.RenderTransform = new TransformGroup { Children = { new ScaleTransform(1, 1), new TranslateTransform() } };
        }
        var group = (TransformGroup)host.RenderTransform;
        var scale = (ScaleTransform)group.Children[0];
        var move = (TranslateTransform)group.Children[1];

        host.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = EaseOut });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(560)) { EasingFunction = Spring });
        var grow = new DoubleAnimation(0.985, 1, TimeSpan.FromMilliseconds(560)) { EasingFunction = Spring };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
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
