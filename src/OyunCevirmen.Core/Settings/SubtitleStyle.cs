namespace OyunCevirmen.Core.Settings;

public enum SubtitleAlign { Left, Center, Right }

/// <summary>Konuşan adının rengi: yazıyla aynı, tek renk, karaktere göre (her karakterin kendi rengi), tüm satır karakterin renginde.</summary>
public enum SpeakerColorMode { SameAsText, Single, PerCharacter, WholeLine }

/// <summary>Yazı kalınlığı. Arayüzde ve kayıtta ad olarak tutulur.</summary>
public enum SubtitleWeight { Normal, SemiBold, Bold, Black }

/// <summary>
/// Canlı altyazı çevirisinin görünümü (ekran çevirisi kutularından ayrı). Boyutlar 1080p ekrana göredir, başka
/// çözünürlükte oranla büyür/küçülür.
/// </summary>
public sealed class SubtitleStyle
{
    /// <summary>Yazı boyutu çarpanı (oyun içinden kısayolla da değişir).</summary>
    public double Scale { get; set; } = 1.0;
    public string TextColor { get; set; } = "#FFFFFF";
    public string BackgroundColor { get; set; } = "#0E1218";
    /// <summary>Arka plan koyuluğu, 0 (yok) – 100 (tam).</summary>
    public int BackgroundOpacity { get; set; } = 88;
    public string FontFamily { get; set; } = "Segoe UI";
    public SubtitleWeight Weight { get; set; } = SubtitleWeight.SemiBold;
    /// <summary>Harflerin dış çizgisi (piksel, 1080p'de). 0: yok.</summary>
    public double Outline { get; set; }
    public string OutlineColor { get; set; } = "#000000";
    /// <summary>Yazının arkasında yumuşak gölge.</summary>
    public bool Shadow { get; set; } = true;
    /// <summary>"ARTHUR: …" gibi satırlarda konuşanın adı satırın başında gösterilsin (kapalıysa ad gizlenir).</summary>
    public bool ShowSpeaker { get; set; } = true;
    /// <summary>Konuşan adının nasıl renkleneceği.</summary>
    public SpeakerColorMode SpeakerMode { get; set; } = SpeakerColorMode.PerCharacter;
    /// <summary>
    /// Eski ayar: konuşanın adı ayrı renkte mi. Artık <see cref="SpeakerMode"/>'dan türer; eski kayıtta false ise
    /// kip "yazıyla aynı" olur.
    /// </summary>
    public bool ColorSpeaker
    {
        get => SpeakerMode != SpeakerColorMode.SameAsText;
        set
        {
            if (!value) SpeakerMode = SpeakerColorMode.SameAsText;
            else if (SpeakerMode == SpeakerColorMode.SameAsText) SpeakerMode = SpeakerColorMode.Single;
        }
    }
    /// <summary>"Tek renk" kipinde adın rengi.</summary>
    public string SpeakerColor { get; set; } = "#FFD60A";
    private Dictionary<string, string> _speakerColors = SpeakerPalette.Defaults();
    /// <summary>
    /// "Karaktere göre" kipinde karakter adı → renk. İlk açılışta GTA VI'nın sık konuşanlarıyla dolu gelir; kullanıcı
    /// oyuna girmeden ekleyip renk seçebilir. Oyunda görülen yeni karakterlere boştaki renk verilir.
    /// </summary>
    public Dictionary<string, string> SpeakerColors
    {
        get => _speakerColors;
        set => _speakerColors = new(value ?? new(), StringComparer.OrdinalIgnoreCase);
    }
    public SubtitleAlign Align { get; set; } = SubtitleAlign.Center;
    /// <summary>Altyazının en fazla genişliği, ekran genişliğinin yüzdesi.</summary>
    public int MaxWidthPercent { get; set; } = 80;
    /// <summary>Köşe yuvarlaklığı, yazı boyutuna oranla (0: köşeli, 1: hap).</summary>
    public double Corner { get; set; } = 0.25;
    /// <summary>Satır aralığı çarpanı.</summary>
    public double LineSpacing { get; set; } = 1.0;
    /// <summary>Altyazıyı yukarı (+) ya da aşağı (−) kaydırma, ekran yüksekliğinin yüzdesi.</summary>
    public double OffsetPercent { get; set; }
    /// <summary>Belirip kaybolma süresi (ms). 0: anında.</summary>
    public int FadeMs { get; set; } = 160;

    public const double MinScale = 0.5, MaxScale = 3.0;

    public SubtitleStyle Clone()
    {
        var c = (SubtitleStyle)MemberwiseClone();
        c._speakerColors = new(_speakerColors, StringComparer.OrdinalIgnoreCase);
        return c;
    }

    /// <summary>Hazır stilin renk ve yazı ayarlarını uygular; boyut, konum ve hizalama kullanıcıda kalır.</summary>
    public void ApplyLook(SubtitleStyle preset)
    {
        TextColor = preset.TextColor;
        BackgroundColor = preset.BackgroundColor;
        BackgroundOpacity = preset.BackgroundOpacity;
        FontFamily = preset.FontFamily;
        Weight = preset.Weight;
        Outline = preset.Outline;
        OutlineColor = preset.OutlineColor;
        Shadow = preset.Shadow;
        SpeakerColor = preset.SpeakerColor;
        Corner = preset.Corner;
    }

    /// <summary>Bu hazır stil seçilince ayrı altyazı penceresinin yazı boyutu.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double WindowFontSize { get; init; } = 48;

    /// <summary>Hazır stil ayrı altyazı penceresine de uygulanır: yazı boyutu ve arka plan koyuluğu.</summary>
    public static void ApplyWindowLook(SubtitleStyle preset, SubtitleWindowSettings window)
    {
        window.FontSize = preset.WindowFontSize;
        window.BackgroundOpacity = preset.BackgroundOpacity;
    }

    /// <summary>Hazır stiller: ad ve görünüm.</summary>
    public static IReadOnlyList<(string Name, SubtitleStyle Style)> Presets { get; } =
    [
        ("Koyu bant", new SubtitleStyle { WindowFontSize = 46 }),
        ("Sinema", new SubtitleStyle
        {
            WindowFontSize = 52,
            TextColor = "#FFFFFF", BackgroundOpacity = 0, Weight = SubtitleWeight.Bold, Outline = 3,
            OutlineColor = "#000000", Shadow = true, SpeakerColor = "#9AD7FF", Corner = 0,
        }),
        ("Klasik sarı", new SubtitleStyle
        {
            WindowFontSize = 50,
            TextColor = "#FFE14D", BackgroundOpacity = 0, Weight = SubtitleWeight.Bold, Outline = 3,
            OutlineColor = "#000000", Shadow = true, SpeakerColor = "#FFFFFF", Corner = 0,
        }),
        ("Yarı saydam", new SubtitleStyle
        {
            WindowFontSize = 46,
            TextColor = "#FFFFFF", BackgroundColor = "#000000", BackgroundOpacity = 55, Weight = SubtitleWeight.SemiBold,
            Shadow = false, SpeakerColor = "#FFD60A", Corner = 0.5,
        }),
        ("Yüksek karşıtlık", new SubtitleStyle
        {
            TextColor = "#FFFF00", BackgroundColor = "#000000", BackgroundOpacity = 100, Weight = SubtitleWeight.Bold,
            Shadow = false, SpeakerColor = "#00FFFF", Corner = 0,
        }),
        ("Kağıt", new SubtitleStyle
        {
            TextColor = "#1B1B1B", BackgroundColor = "#F4EFE3", BackgroundOpacity = 94, Weight = SubtitleWeight.SemiBold,
            Shadow = false, SpeakerColor = "#B4361E", Corner = 0.3, FontFamily = "Georgia",
        }),
        ("Neon", new SubtitleStyle
        {
            TextColor = "#7CFFCB", BackgroundColor = "#061A14", BackgroundOpacity = 82, Weight = SubtitleWeight.SemiBold,
            Outline = 0, Shadow = true, SpeakerColor = "#FF7AD9", Corner = 0.5, FontFamily = "Bahnschrift",
        }),
    ];
}
