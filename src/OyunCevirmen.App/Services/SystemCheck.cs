using System.Diagnostics;
using System.IO;
using System.Management;
using OyunCevirmen.App.Ocr;
using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Translation;

namespace OyunCevirmen.App.Services;

public enum CheckState { Ok, Warning, Error, Info }

/// <summary>Kurulum rehberindeki bir denetim satırı; düzeltme düğmesi isteğe bağlı.</summary>
public sealed class CheckItem
{
    public required string Title { get; init; }
    public required string Detail { get; init; }
    public CheckState State { get; init; }
    public string? ActionText { get; init; }
    public Func<Task>? Action { get; init; }

    public string Icon => State switch
    {
        CheckState.Ok => "✔",
        CheckState.Warning => "!",
        CheckState.Error => "✖",
        _ => "i",
    };

    public string Color => State switch
    {
        CheckState.Ok => "#3DBE7A",
        CheckState.Warning => "#E3A83B",
        CheckState.Error => "#E5534B",
        _ => "#6CA7E8",
    };

    public bool HasAction => Action is not null;
}

/// <summary>Kurulumu adım adım denetler ve tek tıkla düzeltme yolları sunar.</summary>
public static class SystemCheck
{
    public const string OcrCapability = "Language.OCR~~~en-US~0.0.1.0";

    public static async Task<IReadOnlyList<CheckItem>> RunAsync(AppController c)
    {
        var s = c.Settings;
        var list = new List<CheckItem>();

        // 1. Windows sürümü
        var v = Environment.OSVersion.Version;
        list.Add(v.Build >= 19041
            ? new CheckItem { Title = "Windows sürümü", Detail = $"Windows {(v.Build >= 22000 ? "11" : "10")} (derleme {v.Build}) — uygun.", State = CheckState.Ok }
            : new CheckItem { Title = "Windows sürümü", Detail = "Windows 10 sürüm 2004 (derleme 19041) ya da daha yenisi gerekir. Windows Update ile güncelleyin.", State = CheckState.Error });

        // 2. OCR
        var langs = WindowsOcr.AvailableLanguages();
        if (WindowsOcr.HasEnglish())
            list.Add(new CheckItem { Title = "Windows OCR (İngilizce)", Detail = "İngilizce yazı tanıma paketi yüklü: " + string.Join(", ", langs), State = CheckState.Ok });
        else
            list.Add(new CheckItem
            {
                Title = "Windows OCR (İngilizce)",
                Detail = langs.Count == 0
                    ? "Hiç OCR dili yok. İngilizce OCR paketini kurun (yönetici izni ister, ~2 MB) ya da PaddleOCR kullanın."
                    : $"İngilizce OCR paketi yok; şimdilik '{string.Join(", ", langs)}' ile okunuyor (çoğu yazıyı okur). Daha doğru okuma için İngilizce paketini kurun.",
                State = langs.Count == 0 ? CheckState.Error : CheckState.Warning,
                ActionText = "İngilizce OCR paketini kur",
                Action = () => RunElevatedPowerShell($"Add-WindowsCapability -Online -Name '{OcrCapability}'; Write-Host 'Tamam. Oyun Cevirmen''i yeniden baslatin.'; Start-Sleep 4"),
            });

        // 3. Ekran kartı
        var gpus = GpuNames();
        bool nvidia = gpus.Any(g => g.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase));
        list.Add(new CheckItem
        {
            Title = "Ekran kartı",
            Detail = gpus.Count == 0 ? "Ekran kartı bilgisi alınamadı." :
                string.Join(", ", gpus) + (nvidia ? " — Ollama (yerel yapay zekâ) ve PaddleOCR ekran kartında hızlı çalışır." : " — PaddleOCR DirectML ile çalışır; Ollama için NVIDIA önerilir."),
            State = nvidia ? CheckState.Ok : CheckState.Info,
        });

        // 4. PaddleOCR
        list.Add(PaddleOcr.ModelsPresent()
            ? new CheckItem { Title = "PaddleOCR modelleri", Detail = "İndirilmiş. Kaynak ve Okuma sekmesinden OCR motorunu PaddleOCR yapabilirsiniz.", State = CheckState.Ok }
            : new CheckItem
            {
                Title = "PaddleOCR modelleri (isteğe bağlı)",
                Detail = "Süslü/renkli oyun yazılarını daha iyi okur, ekran kartında çalışır. ~15 MB.",
                State = CheckState.Info,
                ActionText = "Modelleri indir",
                Action = async () => await PaddleOcr.DownloadAsync(new Progress<string>(m => c.Status(m)), CancellationToken.None),
            });

        // 5. Gemini
        var key = c.Options.GeminiApiKey;
        if (string.IsNullOrWhiteSpace(key))
            list.Add(new CheckItem
            {
                Title = "Google Gemini anahtarı",
                Detail = "Girilmemiş. En kaliteli çeviri için ücretsiz anahtar alın (Google hesabıyla 1 dakika) ve Çeviri sekmesine yapıştırın.",
                State = s.MainEngine == EngineKind.Gemini ? CheckState.Warning : CheckState.Info,
                ActionText = "Anahtar al (tarayıcıda açılır)",
                Action = () => { Open("https://aistudio.google.com/apikey"); return Task.CompletedTask; },
            });
        else
        {
            try
            {
                var models = await c.Gemini.ListModelsAsync(CancellationToken.None);
                bool hasModel = models.Contains(s.GeminiModel);
                list.Add(new CheckItem
                {
                    Title = "Google Gemini anahtarı",
                    Detail = hasModel ? $"Anahtar geçerli, model '{s.GeminiModel}' kullanılabilir."
                                      : $"Anahtar geçerli ama '{s.GeminiModel}' bulunamadı. Çeviri sekmesinde 'Modelleri getir'e basıp birini seçin (ör. {models.FirstOrDefault()}).",
                    State = hasModel ? CheckState.Ok : CheckState.Warning,
                });
            }
            catch (Exception e)
            {
                list.Add(new CheckItem { Title = "Google Gemini anahtarı", Detail = "Doğrulanamadı: " + e.Message, State = CheckState.Error });
            }
        }

        // 5b. Yerel çeviri (ekran kartı)
        {
            bool present = OyunCevirmen.App.Translation.MarianTranslator.ModelsPresent();
            bool wanted = s.MainEngine == EngineKind.LocalGpu || s.FastEngine == EngineKind.LocalGpu;
            var gpu = Native.GpuAdapters.Best();
            list.Add(new CheckItem
            {
                Title = "Yerel çeviri (ekran kartı)",
                Detail = present ? $"Model indirilmiş. Kart: {gpu?.Name ?? "bulunamadı"}."
                                 : "Model indirilmemiş (~590 MB). İnternetsiz, kotasız çeviri için Çeviri sekmesinden indirin.",
                State = present ? CheckState.Ok : wanted ? CheckState.Warning : CheckState.Info,
            });
        }

        // 6. Ollama
        {
            var ollamaModel = OllamaSetup.TargetModel(s.OllamaModel);
            var (next, text) = await OllamaSetup.StatusAsync(c.Ollama, ollamaModel, CancellationToken.None);
            bool wanted = s.MainEngine == EngineKind.Ollama || s.FastEngine == EngineKind.Ollama;
            Func<Task> setup = async () =>
            {
                var model = await OllamaSetup.RunAsync(c.Ollama, s.OllamaModel, new Progress<(string Text, double Fraction)>(p => c.Status("Ollama: " + p.Text)), CancellationToken.None);
                if (s.OllamaModel != model) { s.OllamaModel = model; c.SaveSettings(); }
                c.Status($"Ollama hazır: {model}.");
            };
            list.Add(next == OllamaSetup.Step.Done
                ? new CheckItem { Title = "Ollama", Detail = text, State = CheckState.Ok }
                : new CheckItem
                {
                    Title = "Ollama (yerel yapay zekâ, isteğe bağlı)",
                    Detail = text + $" Tek tıkla kurulur ve ekran kartınıza uygun model ({ollamaModel}, {OllamaSetup.ModelSizeText(ollamaModel)}) indirilir.",
                    State = wanted ? CheckState.Warning : CheckState.Info,
                    ActionText = next == OllamaSetup.Step.Install ? "Kur ve hazırla" : "Hazırla",
                    Action = setup,
                });
        }

        // 7. Ekran yakalama
        list.Add(c.Overlay.ExcludedFromCapture
            ? new CheckItem { Title = "Çeviri katmanı", Detail = "Katman ekran yakalamadan hariç; kendi yazısını okumaz.", State = CheckState.Ok }
            : new CheckItem { Title = "Çeviri katmanı", Detail = "Windows bu katmanı yakalamadan hariç tutamadı; okurken katman kısa süre gizlenecek.", State = CheckState.Warning });

        // 8. Kısayollar
        list.Add(c.HotkeyErrors.Count == 0
            ? new CheckItem { Title = "Kısayol tuşları", Detail = $"{s.HotkeyScreen} ekranı çevir, {s.HotkeyLive} canlı bölge, {s.HotkeyLiveScreen} canlı tam ekran, {s.HotkeySelectRegion} bölge seç.", State = CheckState.Ok }
            : new CheckItem { Title = "Kısayol tuşları", Detail = string.Join(" ", c.HotkeyErrors) + " Kısayollar sekmesinden değiştirin.", State = CheckState.Warning });

        // 9. İkinci ekran
        if (s.ServerEnabled)
        {
            var ip = Core.Server.SubtitleServer.LocalAddresses().FirstOrDefault() ?? "bilgisayar-ip";
            list.Add(c.Server.IsRunning
                ? new CheckItem
                {
                    Title = "İkinci ekran sunucusu",
                    Detail = $"Açık: http://{ip}:{c.Server.Port}/ekran — telefon bağlanamıyorsa güvenlik duvarı izni verin (ev ağı).",
                    State = CheckState.Ok,
                    ActionText = "Güvenlik duvarı izni ver",
                    Action = () => AllowFirewall(s.ServerPort),
                }
                : new CheckItem { Title = "İkinci ekran sunucusu", Detail = "Başlatılamadı: " + c.Server.LastError, State = CheckState.Error });
        }
        else
        {
            list.Add(new CheckItem { Title = "İkinci ekran / OBS (isteğe bağlı)", Detail = "Kapalı. PS5 oyuncuları için telefon/tablet/TV tarayıcısında altyazı: PS5 ve İkinci Ekran sekmesi.", State = CheckState.Info });
        }

        // 10. Kaynak
        var target = c.ResolveTarget(out var error);
        list.Add(target is not null
            ? new CheckItem { Title = "Görüntü kaynağı", Detail = $"{(s.Source == CaptureSourceKind.Screen ? "Ekran" : "Pencere")}: {target.Name} ({target.Bounds.Width}x{target.Bounds.Height}).", State = CheckState.Ok }
            : new CheckItem { Title = "Görüntü kaynağı", Detail = error, State = CheckState.Warning });

        return list;
    }

    /// <summary>Sanal/USB ekran sürücülerini (uzak masaüstü, USB monitör vb.) eler.</summary>
    internal static bool IsRealGpu(string name)
    {
        string[] skip = ["Basic Display", "Virtual", "USB", "Secondary Display", "Remote", "Parsec", "DisplayLink", "Mirage", "Indirect"];
        return !skip.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<string> GpuNames()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
            return searcher.Get().Cast<ManagementObject>().Select(m => m["Name"]?.ToString() ?? "").Where(n => n.Length > 0)
                .Where(IsRealGpu).ToList();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public static string? OllamaPath()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama", "ollama app.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama", "ollama.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Ollama", "ollama.exe"),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public static bool OllamaInstalled() => OllamaPath() is not null;

    /// <summary>Ollama sunucusunu pencere açmadan başlatır ("ollama serve"); bulunamazsa Ollama uygulamasını açar.</summary>
    public static void StartOllama()
    {
        var path = OllamaPath();
        if (path is null || Process.GetProcessesByName("ollama").Length > 0) return;
        var dir = Path.GetDirectoryName(path)!;
        var server = Path.Combine(dir, "ollama.exe");
        if (File.Exists(server))
        {
            Process.Start(new ProcessStartInfo(server, "serve")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = dir,
            });
            return;
        }
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = dir });
    }

    /// <summary>winget varsa onunla (resmi paket), yoksa indirme sayfasını açar.</summary>
    public static void InstallOllama()
    {
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe",
                "/c title Ollama kuruluyor && winget install --id Ollama.Ollama -e --accept-source-agreements && echo. && echo Kurulum bitti, bu pencereyi kapatabilirsiniz. && pause")
            { UseShellExecute = true });
        }
        catch
        {
            Open("https://ollama.com/download/windows");
        }
    }

    public static Task AllowFirewall(int port) =>
        RunElevatedPowerShell(
            $"netsh advfirewall firewall delete rule name='Oyun Cevirmen {port}' | Out-Null; " +
            $"netsh advfirewall firewall add rule name='Oyun Cevirmen {port}' dir=in action=allow protocol=TCP localport={port} profile=private; " +
            "Start-Sleep 2");

    /// <summary>Yönetici izniyle PowerShell çalıştırır (Windows izin penceresi çıkar).</summary>
    public static async Task RunElevatedPowerShell(string script)
    {
        var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
        var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}")
        {
            UseShellExecute = true,
            Verb = "runas",
        };
        try
        {
            using var p = Process.Start(psi);
            if (p is not null) await p.WaitForExitAsync();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Kullanıcı izin vermedi.
        }
    }

    public static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) { Log.Error("Bağlantı açılamadı", e); }
    }
}
