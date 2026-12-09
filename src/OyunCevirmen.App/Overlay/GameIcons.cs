using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.Overlay;

/// <summary>Hazır yamadan gelen çevirinin hangi oyunun yamasından geldiği (kutuda etiket ve ikon için).</summary>
public sealed record PackTag(string Id, string Title);

/// <summary>
/// Hazır yamaların oyun ikonları. Yama dosyasının adıyla (ör. gta-6.png) "yama-ikonlari" klasöründe bir resim varsa o
/// kullanılır; yoksa oyunun adından kısaltmalı, oyuna özgü renkte bir ikon çizilir (GTA6, RDR2, ER…).
/// </summary>
public static partial class GameIcons
{
    public static string Folder => Path.Combine(SettingsStore.DataDirectory, "yama-ikonlari");

    private static readonly ConcurrentDictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".ico"];

    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
        { "of", "the", "a", "an", "and", "on", "in", "to", "for", "edition", "remastered", "definitive" };

    /// <summary>Bilinen oyunlarda daha tanıdık kısaltma.</summary>
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["call-of-duty-modern-warfare-2019"] = "MW",
        ["death-stranding-directors-cut"] = "DS",
        ["mafia-the-old-country"] = "MAFIA",
        ["marvels-spider-man-2"] = "SM2",
    };

    public static ImageSource For(PackTag tag) => Cache.GetOrAdd(tag.Id, _ => Load(tag));

    private static readonly ConcurrentDictionary<string, byte[]> PngCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>İkonun PNG hali (telefon/TV sayfası için). WPF çizimi arayüz iş parçacığında yapılır.</summary>
    public static byte[]? PngFor(string id, string title)
    {
        if (PngCache.TryGetValue(id, out var cached)) return cached;
        var app = Application.Current;
        if (app is null) return null;
        var bytes = app.Dispatcher.Invoke(() =>
        {
            if (For(new PackTag(id, title)) is not BitmapSource src) return null;
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        });
        if (bytes is not null) PngCache[id] = bytes;
        return bytes;
    }

    private static ImageSource Load(PackTag tag)
    {
        try
        {
            foreach (var ext in Extensions)
            {
                var path = Path.Combine(Folder, tag.Id + ext);
                if (!File.Exists(path)) continue;
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.DecodePixelWidth = 128;
                img.UriSource = new Uri(path);
                img.EndInit();
                img.Freeze();
                return img;
            }
        }
        catch { /* bozuk resim: çizilmiş ikon kullanılır */ }
        return Draw(tag);
    }

    /// <summary>Oyunun adından kısa bir yazı: "Grand Theft Auto VI" → GTA6, "Red Dead Redemption 2" → RDR2.</summary>
    public static string Monogram(string id, string title)
    {
        if (Known.TryGetValue(id, out var known)) return known;
        // Alt başlık ve ekler atılır ("Elden Ring + Shadow of the Erdtree", "Death Stranding 2: On the Beach").
        var main = Regex.Split(title, @"\s*[:+(\-–—]\s+|\s*\(")[0];
        var letters = "";
        var number = "";
        foreach (var raw in main.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var word = raw.Trim('\'', '’', '.', ',');
            if (word.Length == 0 || Stop.Contains(word)) continue;
            if (word.All(char.IsDigit)) { if (word.Length <= 2) number = word; continue; }
            if (Roman(word) is { } r) { number = r.ToString(CultureInfo.InvariantCulture); continue; }
            if (char.IsLetter(word[0]) && letters.Length < 3) letters += char.ToUpperInvariant(word[0]);
        }
        var mono = letters + number;
        return mono.Length > 0 ? mono : title.Trim().Length > 0 ? title.Trim()[..1].ToUpperInvariant() : "?";
    }

    private static int? Roman(string w) => w.ToUpperInvariant() switch
    {
        "II" => 2, "III" => 3, "IV" => 4, "V" => 5, "VI" => 6, "VII" => 7, "VIII" => 8, "IX" => 9, "X" => 10,
        _ => null,
    };

    private static ImageSource Draw(PackTag tag)
    {
        const int size = 128;
        var text = Monogram(tag.Id, tag.Title);
        // Her oyuna sabit bir renk (adından).
        uint h = 2166136261;
        foreach (var c in tag.Id) h = (h ^ c) * 16777619;
        double hue = h % 360;
        var c1 = FromHsl(hue, 0.62, 0.46);
        var c2 = FromHsl((hue + 40) % 360, 0.70, 0.30);

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var bg = new LinearGradientBrush(c1, c2, 45);
            bg.Freeze();
            dc.DrawRoundedRectangle(bg, new Pen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), 4), new Rect(2, 2, size - 4, size - 4), 30, 30);
            var face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal);
            double em = text.Length switch { <= 2 => 58, 3 => 46, 4 => 38, _ => 30 };
            FormattedText Make(double e) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, e, Brushes.White, 1.0);
            var ft = Make(em);
            // Yazı ikona sığmazsa küçültülür (kesilmez).
            double room = size - 20;
            if (ft.WidthIncludingTrailingWhitespace > room) ft = Make(em * room / ft.WidthIncludingTrailingWhitespace);
            dc.DrawText(ft, new Point((size - ft.WidthIncludingTrailingWhitespace) / 2, (size - ft.Height) / 2));
        }
        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    private static Color FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x),
            < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    /// <summary>Altyazı kutusunun sağ üst köşesine oturan, yuvarlatılmış ve gölgeli oyun ikonu.</summary>
    public static FrameworkElement Badge(PackTag tag, double size) => new Border
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(size * 0.24),
        Background = new ImageBrush(For(tag)) { Stretch = Stretch.UniformToFill },
        BorderBrush = new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)),
        BorderThickness = new Thickness(Math.Max(1, size / 32)),
        IsHitTestVisible = false,
        ToolTip = tag.Title,
        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = size * 0.25, ShadowDepth = size * 0.04, Opacity = 0.6 },
    };
}
