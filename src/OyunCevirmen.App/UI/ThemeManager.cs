using System.Windows;
using System.Windows.Media;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.UI;

/// <summary>
/// Programın renk temasını uygular: Theme* fırçalarını uygulama kaynaklarına yazar (XAML bunlara DynamicResource ile bağlı),
/// Fluent'in vurgu anahtarlarını pencerelerde yeniler ve açık/koyu moda geçer.
/// </summary>
public static class ThemeManager
{
    public static ThemePalette Current { get; private set; } = Themes.All[0];
    public static event Action? Changed;

    // Fluent denetimlerinin (onay kutusu, kaydırıcı, liste seçimi…) vurgu anahtarları ve alfaları.
    private static readonly (string Key, byte Alpha)[] AccentKeys =
    [
        ("AccentFillColorDefaultBrush", 0xFF), ("AccentFillColorSecondaryBrush", 0xE6), ("AccentFillColorTertiaryBrush", 0xCC),
        ("CheckBoxCheckBackgroundFillChecked", 0xFF), ("CheckBoxCheckBackgroundFillCheckedPointerOver", 0xE6), ("CheckBoxCheckBackgroundFillCheckedPressed", 0xCC),
        ("CheckBoxCheckBackgroundStrokeChecked", 0xFF), ("CheckBoxCheckBackgroundStrokeCheckedPointerOver", 0xE6), ("CheckBoxCheckBackgroundStrokeCheckedPressed", 0xCC),
        ("RadioButtonOuterEllipseCheckedFill", 0xFF), ("RadioButtonCheckOuterEllipseCheckedFillPointerOver", 0xE6), ("RadioButtonCheckOuterEllipseCheckedFillPressed", 0xCC),
        ("RadioButtonOuterEllipseCheckedStroke", 0xFF), ("RadioButtonOuterEllipseCheckedStrokePointerOver", 0xE6), ("RadioButtonCheckOuterEllipseCheckedStrokePressed", 0xCC),
        ("TextControlFocusedBorderBrush", 0xFF), ("ComboBoxItemPillFillBrush", 0xFF), ("ListViewItemPillFillBrush", 0xFF),
        ("SliderOuterThumbBackground", 0xFF), ("SliderThumbBackground", 0xFF), ("SliderTrackValueFill", 0xFF),
        ("ToggleSwitchFillOn", 0xFF), ("ToggleSwitchFillOnPointerOver", 0xE6), ("ToggleSwitchFillOnPressed", 0xCC),
        ("ListBoxItemSelectedBackgroundThemeBrush", 0x2E), ("ListBoxItemSelectedBackgroundPointerOverThemeBrush", 0x3A),
        ("ListBoxItemSelectedBackgroundPressedThemeBrush", 0x46), ("ListBoxItemBackgroundSelectedPressedThemeBrush", 0x46),
        ("DataGridRowSelectedBackgroundThemeBrush", 0x2E),
    ];

    private static readonly string[] AccentTextKeys =
        ["AccentTextFillColorPrimaryBrush", "AccentTextFillColorSecondaryBrush", "AccentTextFillColorTertiaryBrush", "SliderThumbBackgroundPointerOver"];

    private static readonly string[] OnAccentKeys =
        ["TextOnAccentFillColorPrimaryBrush", "TextOnAccentFillColorSecondaryBrush", "CheckBoxCheckGlyphForegroundChecked",
         "CheckBoxCheckGlyphForegroundCheckedPointerOver", "CheckBoxCheckGlyphForegroundCheckedPressed"];

    public static Color C(string hex, byte alpha = 0xFF)
    {
        var (r, g, b) = Themes.Rgb(hex);
        return Color.FromArgb(alpha, r, g, b);
    }

    private static SolidColorBrush B(string hex, byte alpha = 0xFF)
    {
        var b = new SolidColorBrush(C(hex, alpha));
        b.Freeze();
        return b;
    }

    private static LinearGradientBrush G(Point start, Point end, params (Color Color, double Offset)[] stops)
    {
        var g = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var (c, o) in stops) g.GradientStops.Add(new GradientStop(c, o));
        g.Freeze();
        return g;
    }

    public static string AccentText(ThemePalette p) => p.Light ? Themes.Mix(p.Accent, "#000000", 0.22) : Themes.Mix(p.Accent, "#FFFFFF", 0.35);

    /// <summary>Temayı uygular ve açık pencereleri yeniler.</summary>
    public static void Apply(ThemePalette p)
    {
        Current = p;
        var app = Application.Current;
        if (app is null) return;
        var r = app.Resources;
        string accentText = AccentText(p);
        string tintBase = p.Light ? "#000000" : "#FFFFFF";

        r["ThemeBg"] = B(p.Bg);
        r["ThemeSurface"] = B(p.Surface);
        r["ThemeSurfaceAlt"] = B(Themes.Mix(p.Surface, p.Bg, 0.5));
        r["ThemeBorder"] = B(p.Border);
        r["ThemeBorderStrong"] = B(Themes.Mix(p.Border, p.Text, 0.15));
        r["ThemeTrack"] = B(Themes.Mix(p.Surface, p.Text, 0.12));
        r["ThemeText"] = B(p.Text);
        r["ThemeMuted"] = B(p.Muted);
        r["ThemeAccent"] = B(p.Accent);
        r["AccentBrush"] = B(p.Accent);
        r["ThemeAccent2"] = B(p.Accent2);
        r["ThemeAccentText"] = B(accentText);
        r["ThemeOnAccent"] = B(Themes.OnColor(p.Accent));
        r["ThemeChip"] = p.Light ? B("#FFFFFF", 0xE6) : B(Themes.Mix(p.Bg, "#000000", 0.2), 0xCC);
        r["ThemeChipStrong"] = p.Light ? B("#FFFFFF", 0xF2) : B(Themes.Mix(p.Bg, "#000000", 0.25), 0xE6);
        r["ThemeWhereBg"] = B(p.Bg, 0xF0);
        for (int a = 1; a < 256; a++)
        {
            string hex = a.ToString("X2");
            r["ThemeTint" + hex] = B(tintBase, p.Light ? (byte)Math.Min(255, a * 3 / 4) : (byte)a);
            r["ThemeAccent" + hex] = B(p.Accent, (byte)a);
        }

        r["ThemeSidebarBrush"] = p.Light
            ? G(new Point(0, 0), new Point(0, 1), (C(p.Sidebar), 0), (C(Themes.Mix(p.Sidebar, p.Bg, 0.6)), 1))
            : G(new Point(0, 0), new Point(0, 1), (C(p.Sidebar), 0), (C(Themes.Mix(p.Sidebar, "#000000", 0.38)), 1));
        r["ThemeContentBrush"] = G(new Point(0, 0), new Point(0.4, 1), (C(Themes.Mix(p.Bg, p.Sidebar, 0.6)), 0), (C(p.Bg), 1));
        r["ThemeIndicatorBrush"] = G(new Point(0, 0), new Point(1, 0), (C(p.Accent, 0x30), 0), (C(p.Accent2, 0x0C), 1));
        r["ThemeAccentGradient"] = G(new Point(0, 0), new Point(1, 1), (C(Themes.Mix(p.Accent, "#FFFFFF", 0.25)), 0), (C(p.Accent), 1));
        r["ThemeHeroBrush"] = G(new Point(0, 0), new Point(1, 1),
            (C(Themes.Mix(p.Accent, "#000000", 0.42)), 0),
            (C(Themes.Mix(Themes.Mix(p.Accent, p.Accent2, 0.5), "#000000", 0.45)), 0.6),
            (C(Themes.Mix(p.Accent2, "#000000", 0.4)), 1));

        r["ThemeUpdateBrush"] = G(new Point(0, 0), new Point(1, 1), (C(Themes.Mix("#F5B83D", p.Surface, p.Light ? 0.82 : 0.84)), 0), (C(p.Surface), 0.7));
        r["ThemeDubBrush"] = B(Themes.Mix("#8B5CF6", p.Surface, p.Light ? 0.86 : 0.88));

        ApplyWallpaper(r, p);

        var glow = new RadialGradientBrush(C(p.Accent, 0xCC), C(p.Accent, 0x00));
        glow.GradientStops.Insert(1, new GradientStop(C(p.Accent2, 0x55), 0.55));
        glow.Freeze();
        r["ThemeLogoGlow"] = glow;
        ThemeCursor.Apply(r, p);

        foreach (Window w in app.Windows) ApplyWindow(w);
        Changed?.Invoke();
    }

    private static readonly Dictionary<string, ImageBrush> Wallpapers = new();

    /// <summary>
    /// Oyun temasının arka plan görseli ve üstündeki örtü. Örtü temanın arka plan rengiyle %60–80 kapatır:
    /// görsel sezilir ama yazılar (çoğu zaten düz renkli kartlarda) okunur kalır.
    /// </summary>
    private static void ApplyWallpaper(ResourceDictionary r, ThemePalette p)
    {
        var brush = Themes.HasWallpaper(p.Id) ? Wallpaper(p.Id) : null;
        if (brush is null)
        {
            r["ThemeWallpaper"] = Brushes.Transparent;
            r["ThemeWallpaperShade"] = Brushes.Transparent;
            return;
        }
        r["ThemeWallpaper"] = brush;
        r["ThemeWallpaperShade"] = G(new Point(0, 0), new Point(0.3, 1),
            (C(p.Bg, 0xC8), 0), (C(p.Bg, 0x96), 0.55), (C(p.Bg, 0xB8), 1));
    }

    private static ImageBrush? Wallpaper(string id)
    {
        if (Wallpapers.TryGetValue(id, out var cached)) return cached;
        try
        {
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri($"pack://application:,,,/Assets/Wallpapers/{id}.jpg");
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 1920;
            bmp.EndInit();
            bmp.Freeze();
            var b = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Bottom };
            b.Freeze();
            return Wallpapers[id] = b;
        }
        catch (Exception e)
        {
            Services.Log.Error("Tema arka plan görseli", e);
            return null;
        }
    }

    /// <summary>Pencereye Fluent vurgu anahtarlarını yazar; ana pencere açık/koyu moda da geçer.</summary>
    public static void ApplyWindow(Window w)
    {
        var p = Current;
        foreach (var (key, alpha) in AccentKeys) w.Resources[key] = B(p.Accent, alpha);
        foreach (var key in AccentTextKeys) w.Resources[key] = B(AccentText(p));
        foreach (var key in OnAccentKeys) w.Resources[key] = B(Themes.OnColor(p.Accent));
        w.Resources["ListBoxItemSelectedForegroundThemeBrush"] = B(p.Text);
        // Yalnız temaya tam bağlı pencereler açık moda geçer; diğerleri koyu kalır, vurguyu izler.
        if (w is MainWindow)
        {
#pragma warning disable WPF0001
            var mode = p.Light ? ThemeMode.Light : ThemeMode.Dark;
            if (w.ThemeMode != mode) w.ThemeMode = mode;
#pragma warning restore WPF0001
        }
    }
}
