using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.UI;

/// <summary>
/// Uygulamanın kendi fare imleci: temanın renginde ok ve köşesinde programın simgesi. Tema değişince yeniden çizilir.
/// Normal ok "ThemeCursor", tıklanabilir yerlerdeki "ThemeHandCursor" kaynağı olarak yazılır.
/// </summary>
public static class ThemeCursor
{
    private static BitmapImage? _logo;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    /// <summary>Temaya göre iki imleci üretir ve uygulama kaynaklarına yazar.</summary>
    public static void Apply(ResourceDictionary r, ThemePalette p)
    {
        try
        {
            double scale = 1;
            try { scale = Math.Max(1, GetDpiForSystem() / 96.0); } catch { }
            r["ThemeCursor"] = Make(p, scale, hand: false);
            r["ThemeHandCursor"] = Make(p, scale, hand: true);
        }
        catch (Exception e)
        {
            // İmleç yapılamazsa sistemin imleçleri kullanılır.
            r["ThemeCursor"] = Cursors.Arrow;
            r["ThemeHandCursor"] = Cursors.Hand;
            Services.Log.Error("Tema imleci", e);
        }
    }

    private static Cursor Make(ThemePalette p, double scale, bool hand)
    {
        int size = (int)Math.Round(32 * scale);
        return new Cursor(new MemoryStream(Cur(Png(p, scale, hand), size, (int)Math.Round(2 * scale), (int)Math.Round(1.5 * scale))));
    }

    /// <summary>İmlecin görüntüsü (PNG).</summary>
    internal static byte[] Png(ThemePalette p, double scale, bool hand)
    {
        int size = (int)Math.Round(32 * scale);
        var accent = (Color)ColorConverter.ConvertFromString(p.Accent);
        var accent2 = (Color)ColorConverter.ConvertFromString(p.Accent2);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(scale, scale));
            // Ok: tema renginde dolgu, beyaz kenar ve koyu dış çizgi (açık ve koyu zeminde seçilsin).
            var arrow = Geometry.Parse("M 2,1.5 L 2,22.5 L 7.2,17.6 L 10.6,25.6 L 14,24.2 L 10.7,16.4 L 17.8,16.4 Z");
            var fill = new LinearGradientBrush(Lighten(accent, 0.25), accent2, new Point(0, 0), new Point(1, 1));
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), 3.4) { LineJoin = PenLineJoin.Round }, arrow);
            dc.DrawGeometry(fill, new Pen(Brushes.White, 1.5) { LineJoin = PenLineJoin.Round }, arrow);
            // Köşede programın simgesi; tıklanabilir yerlerde daha büyük ve parlak halkalı.
            var logo = Logo();
            var box = hand ? new Rect(14, 14, 17.5, 17.5) : new Rect(17, 17, 14, 14);
            var center = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
            if (hand)
            {
                var glow = new RadialGradientBrush(Color.FromArgb(0xCC, accent.R, accent.G, accent.B), Color.FromArgb(0, accent.R, accent.G, accent.B));
                dc.DrawEllipse(glow, null, center, box.Width * 0.62, box.Height * 0.62);
            }
            if (logo is not null) dc.DrawImage(logo, box);
            dc.Pop();
        }
        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var png = new MemoryStream();
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        enc.Save(png);
        return png.ToArray();
    }

    /// <summary>PNG'yi tek görüntülü .cur dosyasına sarar (sıcak nokta okun ucu).</summary>
    private static byte[] Cur(byte[] png, int size, int hotX, int hotY)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write((short)0); w.Write((short)2); w.Write((short)1);
        w.Write((byte)(size >= 256 ? 0 : size)); w.Write((byte)(size >= 256 ? 0 : size));
        w.Write((byte)0); w.Write((byte)0);
        w.Write((short)hotX); w.Write((short)hotY);
        w.Write(png.Length); w.Write(22);
        w.Write(png);
        w.Flush();
        return ms.ToArray();
    }

    private static BitmapImage? Logo()
    {
        if (_logo is not null) return _logo;
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.UriSource = new Uri("pack://application:,,,/Assets/app.png");
            b.DecodePixelWidth = 96;
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.EndInit();
            b.Freeze();
            return _logo = b;
        }
        catch { return null; }
    }

    private static Color Lighten(Color c, double t) =>
        Color.FromRgb((byte)(c.R + (255 - c.R) * t), (byte)(c.G + (255 - c.G) * t), (byte)(c.B + (255 - c.B) * t));
}
