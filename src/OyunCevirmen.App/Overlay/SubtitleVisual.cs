using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Text;

namespace OyunCevirmen.App.Overlay;

/// <summary>
/// Altyazı yazısı: dış çizgi (kenarlık), konuşanın adını ayrı renk, satır aralığı ve hizalama destekler.
/// TextBlock bunları yapamadığı için yazı FormattedText ile çizilir.
/// </summary>
public sealed class SubtitleText : FrameworkElement
{
    public string Text { get; init; } = "";
    /// <summary>Baştan kaç karakter konuşanın adı (renklendirilir). 0: yok.</summary>
    public int SpeakerLength { get; init; }
    public Brush? SpeakerBrush { get; init; }
    public double TextSize { get; init; } = 24;
    public FontFamily Family { get; init; } = new("Segoe UI");
    public FontWeight Weight { get; init; } = FontWeights.SemiBold;
    public Brush Fill { get; init; } = Brushes.White;
    public Brush? Stroke { get; init; }
    public double StrokeThickness { get; init; }
    public TextAlignment Align { get; init; } = TextAlignment.Center;
    public double LineSpacing { get; init; } = 1.0;

    private FormattedText Make(double maxWidth)
    {
        var ft = new FormattedText(Text.Length == 0 ? " " : Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(Family, FontStyles.Normal, Weight, FontStretches.Normal), TextSize, Fill,
            VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            TextAlignment = Align,
            Trimming = TextTrimming.None,
        };
        if (Math.Abs(LineSpacing - 1.0) > 0.01) ft.LineHeight = Family.LineSpacing * TextSize * LineSpacing;
        if (!double.IsInfinity(maxWidth) && maxWidth > 1) ft.MaxTextWidth = maxWidth;
        if (SpeakerLength > 0 && SpeakerLength <= Text.Length && SpeakerBrush is not null)
            ft.SetForegroundBrush(SpeakerBrush, 0, SpeakerLength);
        return ft;
    }

    private double Pad => Stroke is null ? 0 : StrokeThickness;

    protected override Size MeasureOverride(Size available)
    {
        double limit = Math.Min(available.Width, MaxWidth) - Pad * 2;
        var ft = Make(limit);
        return new Size(Math.Ceiling(ft.WidthIncludingTrailingWhitespace) + Pad * 2 + 1, Math.Ceiling(ft.Height) + Pad * 2);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var ft = Make(Math.Max(1, RenderSize.Width - Pad * 2));
        var origin = new Point(Pad, Pad);
        if (Stroke is not null && StrokeThickness > 0)
        {
            // Çizgi harf kenarının iki yanına taşar; içteki yarısını üstteki dolgu örter, dışta tam kalınlık kalır.
            var pen = new Pen(Stroke, StrokeThickness * 2) { LineJoin = PenLineJoin.Round };
            dc.DrawGeometry(null, pen, ft.BuildGeometry(origin));
        }
        dc.DrawText(ft, origin);
    }
}

/// <summary>Altyazı balonunu (arka plan + yazı + isteğe bağlı İngilizce aslı) stile göre kurar. Katman ve önizleme ortak kullanır.</summary>
public static class SubtitleVisual
{
    public static Border Build(SubtitleStyle st, string text, string? source, double fontSize, double maxWidth)
    {
        var textColor = OverlayWindow.ParseColor(st.TextColor, Colors.White);
        var fill = Frozen(new SolidColorBrush(textColor));
        var family = new FontFamily(string.IsNullOrWhiteSpace(st.FontFamily) ? "Segoe UI" : st.FontFamily);
        var weight = st.Weight switch
        {
            SubtitleWeight.Normal => FontWeights.Normal,
            SubtitleWeight.Bold => FontWeights.Bold,
            SubtitleWeight.Black => FontWeights.Black,
            _ => FontWeights.SemiBold,
        };
        var align = st.Align switch
        {
            SubtitleAlign.Left => TextAlignment.Left,
            SubtitleAlign.Right => TextAlignment.Right,
            _ => TextAlignment.Center,
        };
        var hAlign = st.Align switch
        {
            SubtitleAlign.Left => HorizontalAlignment.Left,
            SubtitleAlign.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center,
        };
        // Kenarlık kalınlığı yazıyla orantılı büyüsün (ayar 30 px'lik yazıya göre).
        double stroke = Math.Max(0, st.Outline) * fontSize / 30.0;
        Brush? strokeBrush = stroke > 0 ? Frozen(new SolidColorBrush(OverlayWindow.ParseColor(st.OutlineColor, Colors.Black))) : null;

        var bg = OverlayWindow.ParseColor(st.BackgroundColor, Color.FromRgb(14, 18, 24));
        bg.A = (byte)Math.Clamp(st.BackgroundOpacity * 255 / 100, 0, 255);
        bool hasBackground = bg.A > 0;
        var padding = hasBackground
            ? new Thickness(fontSize * 0.5, fontSize * 0.18, fontSize * 0.5, fontSize * 0.22)
            : new Thickness(fontSize * 0.1);

        var (speaker, _) = Speaker.Split(text);
        int speakerLength = st.ColorSpeaker && speaker is not null && text.TrimStart().StartsWith(speaker, StringComparison.Ordinal)
            ? text.IndexOf(':') + 1
            : 0;

        double inner = Math.Max(40, maxWidth - padding.Left - padding.Right);
        var main = new SubtitleText
        {
            Text = text.Trim(),
            SpeakerLength = speakerLength,
            SpeakerBrush = speakerLength > 0 ? Frozen(new SolidColorBrush(OverlayWindow.ParseColor(st.SpeakerColor, Colors.Gold))) : null,
            TextSize = fontSize,
            Family = family,
            Weight = weight,
            Fill = fill,
            Stroke = strokeBrush,
            StrokeThickness = stroke,
            Align = align,
            LineSpacing = Math.Clamp(st.LineSpacing, 0.8, 2.0),
            MaxWidth = inner,
            HorizontalAlignment = hAlign,
        };
        if (st.Shadow)
            main.Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = Math.Max(4, fontSize * 0.28),
                ShadowDepth = Math.Max(1, fontSize * 0.05),
                Direction = 300,
                Opacity = 0.9,
            };

        var panel = new StackPanel();
        panel.Children.Add(main);
        if (!string.IsNullOrWhiteSpace(source))
        {
            var dim = textColor;
            dim.A = 200;
            panel.Children.Add(new SubtitleText
            {
                Text = source.Trim(),
                TextSize = Math.Max(10, fontSize * 0.55),
                Family = family,
                Weight = FontWeights.Normal,
                Fill = Frozen(new SolidColorBrush(dim)),
                Stroke = strokeBrush,
                StrokeThickness = stroke * 0.6,
                Align = align,
                MaxWidth = inner,
                HorizontalAlignment = hAlign,
                Margin = new Thickness(0, fontSize * 0.12, 0, 0),
            });
        }

        return new Border
        {
            Background = hasBackground ? Frozen(new SolidColorBrush(bg)) : Brushes.Transparent,
            CornerRadius = new CornerRadius(fontSize * Math.Clamp(st.Corner, 0, 1.2)),
            Padding = padding,
            Child = panel,
            IsHitTestVisible = false,
        };
    }

    private static Brush Frozen(SolidColorBrush b)
    {
        b.Freeze();
        return b;
    }
}
