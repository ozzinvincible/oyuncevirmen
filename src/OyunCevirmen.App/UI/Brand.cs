using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OyunCevirmen.App.UI;

/// <summary>
/// Uygulamanın logosu: iki yarıdan oluşan bir oyun kolu. Sol yarı turkuaz, üstünde "T"; sağ yarı sıcak pembe-turuncu,
/// üstünde "R". İki yarı ortada birleşip "TR" olur. Simge dosyaları ve açılış animasyonu bu çizimden üretilir.
/// Tüm ölçüler 256 × 256 birimlik tuvale göredir.
/// </summary>
public static class Brand
{
    public static readonly Color Teal1 = Color.FromRgb(0x63, 0xF5, 0xD2);
    public static readonly Color Teal2 = Color.FromRgb(0x12, 0x9F, 0xD4);
    public static readonly Color Warm1 = Color.FromRgb(0xFF, 0x6A, 0x95);
    public static readonly Color Warm2 = Color.FromRgb(0xFF, 0xB8, 0x45);
    public static readonly Color Night1 = Color.FromRgb(0x07, 0x0B, 0x17);
    public static readonly Color Night2 = Color.FromRgb(0x18, 0x24, 0x40);

    // Oyun kolunun sol yarısı (sağ yarı bunun aynası). Orta çizgi x = 128.
    private const string LeftPath =
        "M128,74 L86,74 C58,74 44,90 38,116 L25,172 C20,196 36,212 57,205 C68,201 76,190 84,177 L95,162 L128,162 Z";

    /// <summary>Gövdenin dikey ortası tuvalin ortasına gelsin diye kaydırma.</summary>
    public const double BodyShiftY = -12;

    public static Geometry Half(bool right, bool letter)
    {
        Geometry body = Geometry.Parse(LeftPath);
        if (right)
        {
            var mirrored = PathGeometry.CreateFromGeometry(body);
            mirrored.Transform = new ScaleTransform(-1, 1, 128, 0);
            body = PathGeometry.CreateFromGeometry(mirrored);
        }
        if (!letter)
        {
            body.Freeze();
            return body;
        }
        var glyph = Glyph(right ? "R" : "T", right ? 172 : 84, 117);
        var cut = new CombinedGeometry(GeometryCombineMode.Exclude, body, glyph);
        cut.Freeze();
        return cut;
    }

    /// <summary>Harfi verilen noktaya ortalanmış geometri olarak verir.</summary>
    private static Geometry Glyph(string text, double cx, double cy)
    {
        var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal);
        FormattedText Make(string t) => new(t, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 62, Brushes.Black, 1.0);
        var geometry = Make(text).BuildGeometry(new Point(0, 0));
        var reference = geometry.Bounds;
        var g = PathGeometry.CreateFromGeometry(geometry);
        g.Transform = new TranslateTransform(cx - (reference.Left + reference.Width / 2), cy - (reference.Top + reference.Height / 2));
        return PathGeometry.CreateFromGeometry(g);
    }

    public static Brush LeftBrush() => Frozen(new LinearGradientBrush(Teal1, Teal2, new Point(0.2, 0), new Point(0.8, 1)));
    public static Brush RightBrush() => Frozen(new LinearGradientBrush(Warm1, Warm2, new Point(0.8, 0), new Point(0.2, 1)));

    /// <summary>Simge çizimi (256 birim). letters: küçük boyutlarda (≤ 24 px) harfler okunmaz, düz yarılar çizilir.</summary>
    public static DrawingGroup Icon(bool letters, bool background = true)
    {
        var dg = new DrawingGroup();
        using (var dc = dg.Open())
        {
            if (background)
            {
                var plate = new RectangleGeometry(new Rect(6, 6, 244, 244), 58, 58);
                dc.DrawGeometry(Frozen(new LinearGradientBrush(Night2, Night1, new Point(0, 0), new Point(1, 1))), null, plate);
                // Ortadan yayılan hafif ışık: iki rengin buluştuğu yer.
                var glow = new RadialGradientBrush(Color.FromArgb(0x70, 0x6A, 0x7C, 0xFF), Color.FromArgb(0, 0x6A, 0x7C, 0xFF))
                {
                    Center = new Point(0.5, 0.48), GradientOrigin = new Point(0.5, 0.48), RadiusX = 0.55, RadiusY = 0.5,
                };
                dc.DrawGeometry(Frozen(glow), null, plate);
                dc.DrawGeometry(null, new Pen(Frozen(new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF))), 3), new RectangleGeometry(new Rect(7.5, 7.5, 241, 241), 57, 57));
            }
            dc.PushTransform(new TranslateTransform(0, BodyShiftY));
            // Yarılar arasında ince bir boşluk: iki parça ortada buluşuyor.
            dc.PushTransform(new TranslateTransform(-3.5, 0));
            dc.DrawGeometry(LeftBrush(), null, Half(false, letters));
            dc.Pop();
            dc.PushTransform(new TranslateTransform(3.5, 0));
            dc.DrawGeometry(RightBrush(), null, Half(true, letters));
            dc.Pop();
            dc.Pop();
        }
        dg.Freeze();
        return dg;
    }

    public static BitmapSource Render(int size, bool? letters = null)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(size / 256.0, size / 256.0));
            dc.DrawDrawing(Icon(letters ?? size > 24));
        }
        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>Simge dosyalarını üretir: app.ico (16–256 px) ve app.png (512 px).</summary>
    public static void Export(string directory)
    {
        Directory.CreateDirectory(directory);
        SavePng(Render(512), Path.Combine(directory, "app.png"));
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
        foreach (var s in sizes) SavePng(Render(s), Path.Combine(directory, $"simge-{s}.png"));
        WriteIco(sizes.Select(s => Render(s)).ToList(), Path.Combine(directory, "app.ico"));
    }

    private static void SavePng(BitmapSource bmp, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    /// <summary>
    /// ICO yazar: 256 px PNG, küçükler klasik 32 bit DIB (her yükleyici - görev çubuğu, tepsi simgesi - okusun diye).
    /// </summary>
    private static void WriteIco(IReadOnlyList<BitmapSource> images, string path)
    {
        var blobs = new List<byte[]>();
        foreach (var img in images)
        {
            if (img.PixelWidth >= 256)
            {
                using var ms = new MemoryStream();
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(img));
                enc.Save(ms);
                blobs.Add(ms.ToArray());
                continue;
            }
            int w = img.PixelWidth, h = img.PixelHeight;
            var bgra = new byte[w * h * 4];
            new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0).CopyPixels(bgra, w * 4, 0);
            int maskStride = ((w + 31) / 32) * 4;
            using var dib = new MemoryStream();
            using (var bw = new BinaryWriter(dib, System.Text.Encoding.ASCII, leaveOpen: true))
            {
                bw.Write(40); bw.Write(w); bw.Write(h * 2); bw.Write((short)1); bw.Write((short)32);
                bw.Write(0); bw.Write(w * h * 4 + maskStride * h); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
                for (int y = h - 1; y >= 0; y--) bw.Write(bgra, y * w * 4, w * 4);
                for (int y = h - 1; y >= 0; y--)
                {
                    var row = new byte[maskStride];
                    for (int x = 0; x < w; x++)
                        if (bgra[(y * w + x) * 4 + 3] == 0) row[x / 8] |= (byte)(0x80 >> (x % 8));
                    bw.Write(row);
                }
            }
            blobs.Add(dib.ToArray());
        }
        using var fs = File.Create(path);
        using var o = new BinaryWriter(fs);
        o.Write((short)0); o.Write((short)1); o.Write((short)images.Count);
        int offset = 6 + 16 * images.Count;
        for (int i = 0; i < images.Count; i++)
        {
            int size = images[i].PixelWidth;
            o.Write((byte)(size >= 256 ? 0 : size)); o.Write((byte)(size >= 256 ? 0 : size));
            o.Write((byte)0); o.Write((byte)0); o.Write((short)1); o.Write((short)32);
            o.Write(blobs[i].Length); o.Write(offset);
            offset += blobs[i].Length;
        }
        foreach (var b in blobs) o.Write(b);
    }

    private static Brush Frozen(Brush b)
    {
        b.Freeze();
        return b;
    }
}
