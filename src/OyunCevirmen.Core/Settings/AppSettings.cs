using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using OyunCevirmen.Core.Text;

namespace OyunCevirmen.Core.Settings;

public enum EngineKind { Gemini, Ollama, OpenAiCompatible, GoogleFree, MyMemory }

public enum CaptureSourceKind { Screen, Window }

public enum OcrEngineKind { Windows, Paddle }

public enum SubtitlePlacement { CoverRegion, BottomBar, AboveRegion }

public sealed class GlossaryEntry
{
    public string Source { get; set; } = "";
    public string Target { get; set; } = "";
}

/// <summary>Oyuna özel ayarlar: bağlam (çevirmene oyunu anlatır), terim sözlüğü, yama dosyası, okuma bölgesi.</summary>
public sealed class GameProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = "Genel";
    public string Context { get; set; } = "";
    public List<GlossaryEntry> Glossary { get; set; } = new();
    public string? PackPath { get; set; }
    public TextBox? Region { get; set; }
    /// <summary>Bu profil açıkken kullanılacak pencere (boşsa genel ayar geçerli).</summary>
    public string? WindowTitle { get; set; }
}

public sealed class AppSettings
{
    public int Version { get; set; } = 1;

    // --- Çeviri ---
    public EngineKind MainEngine { get; set; } = EngineKind.Gemini;
    public bool HybridEnabled { get; set; } = true;
    public EngineKind FastEngine { get; set; } = EngineKind.MyMemory;
    public string SourceLanguage { get; set; } = "en";
    public string TargetLanguage { get; set; } = "tr";
    public bool UsePacks { get; set; } = true;

    public string GeminiModel { get; set; } = "gemini-2.5-flash";
    /// <summary>DPAPI ile şifrelenmiş anahtar (base64). Düz metin hiç saklanmaz.</summary>
    public string GeminiApiKeyProtected { get; set; } = "";
    public int GeminiMinIntervalMs { get; set; } = 1000;

    public string OllamaUrl { get; set; } = "http://localhost:11434";
    public string OllamaModel { get; set; } = "gemma3:12b";

    public string OpenAiUrl { get; set; } = "http://localhost:1234/v1";
    public string OpenAiModel { get; set; } = "";
    /// <summary>İsteğe bağlı: MyMemory günlük ücretsiz sınırını 5.000'den 50.000 karaktere çıkarır.</summary>
    public string MyMemoryEmail { get; set; } = "";
    public string OpenAiKeyProtected { get; set; } = "";

    // --- Yakalama ve okuma ---
    public CaptureSourceKind Source { get; set; } = CaptureSourceKind.Screen;
    public int MonitorIndex { get; set; }
    public string WindowTitle { get; set; } = "";
    public OcrEngineKind Ocr { get; set; } = OcrEngineKind.Windows;
    /// <summary>Boşsa otomatik: en-US, yoksa yüklü bir Latin alfabeli dil.</summary>
    public string OcrLanguage { get; set; } = "";
    public bool PaddleUseGpu { get; set; } = true;
    public TextBox Region { get; set; } = new(0.15, 0.72, 0.85, 0.96);
    public int LiveFps { get; set; } = 4;
    public int LiveScreenIntervalMs { get; set; } = 1200;

    // --- Görünüm ---
    public double FontScale { get; set; } = 1.0;
    public int BackgroundOpacity { get; set; } = 95;
    public string TextColor { get; set; } = "#FFFFFF";
    public string BackgroundColor { get; set; } = "#0E1218";
    public string FontFamily { get; set; } = "Segoe UI";
    public SubtitlePlacement Placement { get; set; } = SubtitlePlacement.CoverRegion;
    public double BarBottomPercent { get; set; } = 8;
    public double BarFontSize { get; set; } = 30;
    public bool ShowSourceInBar { get; set; }
    /// <summary>Tam ekran çevirinin ekranda kalma süresi (sn). 0: kısayola tekrar basılana kadar.</summary>
    public int ScreenTranslateSeconds { get; set; }

    // --- Kısayollar ---
    public string HotkeyScreen { get; set; } = "F9";
    public string HotkeyLive { get; set; } = "F10";
    public string HotkeyLiveScreen { get; set; } = "Ctrl+F10";
    public string HotkeySelectRegion { get; set; } = "Ctrl+F9";
    public string HotkeyToggleOverlay { get; set; } = "Ctrl+Shift+F9";
    public string HotkeyVision { get; set; } = "Ctrl+Alt+F9";

    // --- İkinci ekran / OBS ---
    public bool ServerEnabled { get; set; }
    public int ServerPort { get; set; } = 8787;

    // --- Profiller ---
    public List<GameProfile> Profiles { get; set; } = new() { new GameProfile { Id = "genel", Name = "Genel" } };
    public string ActiveProfileId { get; set; } = "genel";

    public bool FirstRunDone { get; set; }
    public bool StartMinimized { get; set; }

    [JsonIgnore]
    public GameProfile ActiveProfile
    {
        get
        {
            var p = Profiles.FirstOrDefault(x => x.Id == ActiveProfileId);
            if (p is null)
            {
                if (Profiles.Count == 0) Profiles.Add(new GameProfile { Id = "genel", Name = "Genel" });
                p = Profiles[0];
                ActiveProfileId = p.Id;
            }
            return p;
        }
    }

    /// <summary>Etkin bölge: profilin bölgesi varsa o, yoksa genel bölge.</summary>
    [JsonIgnore]
    public TextBox EffectiveRegion => ActiveProfile.Region ?? Region;
}

public static class SettingsStore
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DataDirectory
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OyunCevirmen");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsPath => Path.Combine(DataDirectory, "ayarlar.json");

    public static AppSettings Load(string? path = null)
    {
        path ??= SettingsPath;
        foreach (var candidate in new[] { path, path + ".bak" })
        {
            try
            {
                if (!File.Exists(candidate)) continue;
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(candidate), Json);
                if (s is not null)
                {
                    if (s.Profiles.Count == 0) s.Profiles.Add(new GameProfile { Id = "genel", Name = "Genel" });
                    return s;
                }
            }
            catch
            {
                // Bozuk dosya: yedeğe ya da varsayılana düş.
            }
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings, string? path = null)
    {
        path ??= SettingsPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = JsonSerializer.Serialize(settings, Json);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        if (File.Exists(path)) File.Copy(path, path + ".bak", overwrite: true);
        File.Move(tmp, path, overwrite: true);
    }
}
