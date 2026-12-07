using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography.X509Certificates;
using OyunCevirmen.App.Native;
using OyunCevirmen.Core.Translation;

namespace OyunCevirmen.App.Services;

/// <summary>
/// Ollama'yı tek tıkla hazırlar: yoksa resmî kurulum dosyasını indirip sessizce kurar, çalıştırır,
/// ekran kartı belleğine uygun modeli indirir. Her adım zaten yapılmışsa atlanır.
/// </summary>
public static class OllamaSetup
{
    public const string InstallerUrl = "https://ollama.com/download/OllamaSetup.exe";

    public enum Step { Install, Start, Model, Done }

    /// <summary>Ayarlardaki varsayılan model (kullanıcı değiştirmediyse karta göre seçilir).</summary>
    public const string DefaultModel = "gemma3:12b";

    /// <summary>Kurulumda indirilecek model: ayarlı model, ayar varsayılansa karta uygun olan.</summary>
    public static string TargetModel(string currentModel) =>
        currentModel != DefaultModel && !string.IsNullOrWhiteSpace(currentModel) ? currentModel : RecommendedModel();

    /// <summary>Ekran kartı belleğine göre önerilen çeviri modeli.</summary>
    public static string RecommendedModel()
    {
        var gb = (GpuAdapters.Best()?.DedicatedMemory ?? 0) / 1073741824.0;
        return gb >= 13 ? "gemma3:12b" : gb >= 6.5 ? "gemma3:4b" : "gemma3:1b";
    }

    public static string ModelSizeText(string model) => model switch
    {
        "gemma3:12b" => "~8 GB",
        "gemma3:4b" => "~3,3 GB",
        "gemma3:1b" => "~0,8 GB",
        "qwen3:14b" => "~9 GB",
        "qwen3:8b" => "~5 GB",
        _ => "birkaç GB",
    };

    /// <summary>Model listede var mı ("gemma3:12b" ↔ "gemma3:12b", "llama3" ↔ "llama3:latest").</summary>
    public static bool HasModel(IEnumerable<string> installed, string model) =>
        installed.Any(n => n.Equals(model, StringComparison.OrdinalIgnoreCase)
                           || (!model.Contains(':') && n.Equals(model + ":latest", StringComparison.OrdinalIgnoreCase)));

    /// <summary>Şu anki durum: hangi adımdan başlanacak?</summary>
    public static async Task<(Step Next, string Text)> StatusAsync(OllamaTranslator ollama, string model, CancellationToken ct)
    {
        if (!SystemCheck.OllamaInstalled() && !await ollama.IsRunningAsync(ct))
            return (Step.Install, "Ollama kurulu değil.");
        if (!await ollama.IsRunningAsync(ct))
            return (Step.Start, "Ollama kurulu ama çalışmıyor.");
        try
        {
            var models = await ollama.ListModelsAsync(ct);
            if (!HasModel(models, model)) return (Step.Model, $"Ollama çalışıyor; '{model}' modeli henüz indirilmemiş.");
        }
        catch (Exception e) { return (Step.Start, "Ollama'ya ulaşılamadı: " + e.Message); }
        return (Step.Done, $"Hazır: Ollama çalışıyor, '{model}' indirilmiş.");
    }

    /// <summary>Eksik adımları sırayla yapar. Dönen değer kullanılacak model adıdır.</summary>
    public static async Task<string> RunAsync(OllamaTranslator ollama, string currentModel, IProgress<(string Text, double Fraction)> progress, CancellationToken ct)
    {
        // 1. Kurulum
        if (!SystemCheck.OllamaInstalled() && !await ollama.IsRunningAsync(ct))
        {
            await InstallAsync(progress, ct);
            if (!SystemCheck.OllamaInstalled()) throw new InvalidOperationException("Ollama kurulamadı. Kurulum penceresi kapatıldıysa tekrar deneyin.");
        }

        // 2. Çalıştırma
        if (!await ollama.IsRunningAsync(ct))
        {
            progress.Report(("Ollama başlatılıyor…", -1));
            SystemCheck.StartOllama();
            var until = DateTime.UtcNow.AddSeconds(45);
            while (!await ollama.IsRunningAsync(ct))
            {
                if (DateTime.UtcNow > until) throw new TimeoutException("Ollama başlatıldı ama yanıt vermiyor. Bilgisayarı yeniden başlatıp tekrar deneyin.");
                await Task.Delay(1000, ct);
            }
        }

        // 3. Model: ayarlı model zaten inmişse o. Ayar hâlâ varsayılansa karta uygun önerilen model,
        // kullanıcı başka bir model yazdıysa onun seçimi.
        var installed = await ollama.ListModelsAsync(ct);
        var model = HasModel(installed, currentModel) || (currentModel != DefaultModel && !string.IsNullOrWhiteSpace(currentModel))
            ? currentModel : RecommendedModel();
        if (!HasModel(installed, model))
        {
            progress.Report(($"{model} indiriliyor ({ModelSizeText(model)})…", -1));
            await ollama.PullAsync(model, new Progress<(string Status, double Fraction)>(p =>
                progress.Report((p.Fraction >= 0 ? $"{model} indiriliyor: %{p.Fraction * 100:0} ({ModelSizeText(model)})" : $"{model}: {Turkish(p.Status)}", p.Fraction))), ct);
        }
        progress.Report(($"Hazır: {model}", 1));
        return model;
    }

    private static string Turkish(string status) => status switch
    {
        "pulling manifest" => "bilgiler alınıyor…",
        "verifying sha256 digest" => "doğrulanıyor…",
        "writing manifest" => "kaydediliyor…",
        "success" => "tamam",
        _ when status.StartsWith("pulling", StringComparison.OrdinalIgnoreCase) => "indiriliyor…",
        _ => status,
    };

    /// <summary>Resmî kurulum dosyasını indirir, Ollama imzasını doğrular ve sessizce kurar (yönetici izni gerekmez).</summary>
    private static async Task InstallAsync(IProgress<(string Text, double Fraction)> progress, CancellationToken ct)
    {
        var dir = Path.Combine(Path.GetTempPath(), "OyunCevirmen-ollama");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "OllamaSetup.exe");

        using (var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
        using (var res = await http.GetAsync(InstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            res.EnsureSuccessStatusCode();
            var total = res.Content.Headers.ContentLength ?? 0;
            await using var src = await res.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(file);
            var buf = new byte[1 << 20];
            long got = 0;
            int n;
            var last = DateTime.MinValue;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                got += n;
                if ((DateTime.UtcNow - last).TotalMilliseconds > 250)
                {
                    last = DateTime.UtcNow;
                    progress.Report(total > 0
                        ? ($"Ollama indiriliyor: {got / 1048576.0:0} / {total / 1048576.0:0} MB", got / (double)total)
                        : ($"Ollama indiriliyor: {got / 1048576.0:0} MB", -1));
                }
            }
        }

        progress.Report(("İndirilen dosyanın imzası doğrulanıyor…", -1));
        if (!IsSignedByOllama(file))
        {
            try { File.Delete(file); } catch { }
            throw new InvalidOperationException("İndirilen kurulum dosyası Ollama imzası taşımıyor; güvenlik için çalıştırılmadı.");
        }

        progress.Report(("Ollama kuruluyor (1-2 dakika)…", -1));
        using var p = Process.Start(new ProcessStartInfo(file, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-")
        {
            UseShellExecute = true,
            WorkingDirectory = dir,
        }) ?? throw new InvalidOperationException("Kurulum başlatılamadı.");
        await p.WaitForExitAsync(ct);
        try { File.Delete(file); } catch { }
        if (p.ExitCode != 0) throw new InvalidOperationException($"Ollama kurulumu tamamlanamadı (kod {p.ExitCode}).");
    }

    private static bool IsSignedByOllama(string file)
    {
        try
        {
#pragma warning disable SYSLIB0057
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
#pragma warning restore SYSLIB0057
            if (!cert.Subject.Contains("Ollama", StringComparison.OrdinalIgnoreCase)) return false;
            using var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            return chain.Build(cert);
        }
        catch
        {
            return false;
        }
    }
}
