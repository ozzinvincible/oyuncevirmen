using System.Globalization;

namespace OyunCevirmen.Core.Settings;

/// <summary>Programın renk teması: seçili hazır tema ve kullanıcının değiştirdiği renkler.</summary>
public sealed class ThemeSettings
{
    public string Preset { get; set; } = "siyah";
    /// <summary>Renk adı (Themes.Slots) → #RRGGBB. Boşsa hazır temanın rengi kullanılır.</summary>
    public Dictionary<string, string> Custom { get; set; } = new();
}

/// <summary>Bir temanın renk skalası.</summary>
public sealed record ThemePalette(
    string Id, string Name, bool Light,
    string Bg, string Sidebar, string Surface, string Border,
    string Text, string Muted, string Accent, string Accent2)
{
    public string Get(string slot) => slot switch
    {
        "Bg" => Bg, "Sidebar" => Sidebar, "Surface" => Surface, "Border" => Border,
        "Text" => Text, "Muted" => Muted, "Accent" => Accent, "Accent2" => Accent2,
        _ => throw new ArgumentException(slot),
    };

    public ThemePalette With(string slot, string hex) => slot switch
    {
        "Bg" => this with { Bg = hex }, "Sidebar" => this with { Sidebar = hex },
        "Surface" => this with { Surface = hex }, "Border" => this with { Border = hex },
        "Text" => this with { Text = hex }, "Muted" => this with { Muted = hex },
        "Accent" => this with { Accent = hex }, "Accent2" => this with { Accent2 = hex },
        _ => this,
    };
}

public static class Themes
{
    /// <summary>Kullanıcının değiştirebildiği renkler (ayar anahtarı, görünen ad).</summary>
    public static readonly IReadOnlyList<(string Slot, string Label)> Slots = new[]
    {
        ("Accent", "Vurgu"), ("Accent2", "İkinci vurgu"), ("Bg", "Arka plan"), ("Sidebar", "Kenar çubuğu"),
        ("Surface", "Kart yüzeyi"), ("Border", "Kenar çizgisi"), ("Text", "Yazı"), ("Muted", "Soluk yazı"),
    };

    public static readonly IReadOnlyList<ThemePalette> All = new[]
    {
        new ThemePalette("siyah", "Siyah", false, "#0D0F13", "#12161C", "#151A20", "#212831", "#F3F5F8", "#8E99A8", "#2FD3A8", "#3B82F6"),
        new ThemePalette("beyaz", "Beyaz", true, "#F4F6F9", "#FFFFFF", "#FFFFFF", "#DCE1E8", "#12161C", "#5B6573", "#0E9F7E", "#2563EB"),
        new ThemePalette("gta6", "GTA 6", false, "#140B1A", "#1B0E22", "#22122B", "#3A1F45", "#FFF1F7", "#B79AC0", "#FF4FA3", "#FF9A3C"),
        new ThemePalette("cyberpunk", "Cyberpunk", false, "#0A0B10", "#0F1118", "#141722", "#2A2E3D", "#F2F4F8", "#8A91A6", "#FCEE0A", "#00F0FF"),
        new ThemePalette("codmw4", "COD MW4", false, "#0E100D", "#131611", "#191C16", "#2C3127", "#EDEFE6", "#9AA08E", "#9FD356", "#E8A33D"),
        new ThemePalette("rdr2", "RDR2", false, "#140D0A", "#1A110D", "#21160F", "#3A2819", "#F6EBDD", "#B49C84", "#E0662B", "#E8B04A"),
        new ThemePalette("eldenring", "Elden Ring", false, "#0E0D0B", "#141210", "#1A1714", "#322C22", "#F3ECDC", "#A99C82", "#E2B84E", "#7FA7C9"),
        new ThemePalette("deathstranding", "Death Stranding", false, "#0B0F12", "#10161A", "#151C21", "#26323A", "#EEF3F5", "#8C9BA4", "#E8A33A", "#4FB0D8"),
    };

    /// <summary>Arka plan görseli olan oyun temaları (görsel: Assets/Wallpapers/{id}.jpg).</summary>
    public static bool HasWallpaper(string id) => id is "gta6" or "cyberpunk" or "codmw4" or "rdr2" or "eldenring" or "deathstranding";

    public static ThemePalette Preset(string? id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];

    /// <summary>Hazır tema + geçerli özel renkler.</summary>
    public static ThemePalette Resolve(ThemeSettings? s)
    {
        var p = Preset(s?.Preset);
        if (s?.Custom is null) return p;
        foreach (var (slot, _) in Slots)
            if (s.Custom.TryGetValue(slot, out var hex) && Normalize(hex) is { } ok)
                p = p.With(slot, ok);
        return p;
    }

    /// <summary>"#RGB", "RRGGBB", "#RRGGBB" → "#RRGGBB"; geçersizse null.</summary>
    public static string? Normalize(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var h = hex.Trim().TrimStart('#');
        if (h.Length == 3) h = string.Concat(h.Select(c => $"{c}{c}"));
        if (h.Length == 8) h = h[2..]; // #AARRGGBB → alfa atılır
        if (h.Length != 6 || !int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _)) return null;
        return "#" + h.ToUpperInvariant();
    }

    public static (byte R, byte G, byte B) Rgb(string hex)
    {
        var h = (Normalize(hex) ?? "#000000")[1..];
        return (Convert.ToByte(h[..2], 16), Convert.ToByte(h[2..4], 16), Convert.ToByte(h[4..], 16));
    }

    /// <summary>Göreli parlaklık (WCAG, 0-1).</summary>
    public static double Luminance(string hex)
    {
        var (r, g, b) = Rgb(hex);
        static double Lin(byte c) { double v = c / 255.0; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
        return 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b);
    }

    /// <summary>Bu rengin üstündeki yazı için okunaklı renk: açık zeminde koyu, koyu zeminde beyaz.</summary>
    public static string OnColor(string hex) => Luminance(hex) > 0.36 ? "#0B0D10" : "#FFFFFF";

    /// <summary>İki rengi karıştırır (t=0: a, t=1: b).</summary>
    public static string Mix(string a, string b, double t)
    {
        var (r1, g1, b1) = Rgb(a);
        var (r2, g2, b2) = Rgb(b);
        byte M(byte x, byte y) => (byte)Math.Round(x + (y - x) * Math.Clamp(t, 0, 1));
        return $"#{M(r1, r2):X2}{M(g1, g2):X2}{M(b1, b2):X2}";
    }
}
