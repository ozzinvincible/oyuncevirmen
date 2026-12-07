using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OyunCevirmen.App.Capture;
using OyunCevirmen.App.Ocr;
using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Text;
using OyunCevirmen.Core.Translation;

namespace OyunCevirmen.App.Services;

/// <summary>
/// Arayüzsüz deneme: OyunCevirmen.exe --selftest [--image dosya.png | --screen] [--paddle] [--cpu] [--engine google|gemini|ollama] --out sonuc.txt
/// Görüntüyü okur, gruplar, çevirir ve sonucu dosyaya yazar (geliştirme ve sorun giderme için).
/// </summary>
public static class SelfTest
{
    public static int Run(string[] args)
    {
        string Arg(string name, string def = "")
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : def;
        }
        var outPath = Arg("--out", Path.Combine(SettingsStore.DataDirectory, "selftest.txt"));
        var sb = new StringBuilder();
        int code = 0;
        try
        {
            code = RunAsync(args, Arg, sb).GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            sb.AppendLine("HATA: " + e);
            code = 1;
        }
        File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(false));
        return code;
    }

    /// <summary>Hız ölçümü için sabit oyun cümleleri (ekran okumadan bağımsız, her sürümde aynı).</summary>
    private static readonly string[] BenchSentences =
    [
        "Continue", "New Game", "Load Game", "Options", "Quit to Desktop", "Inventory", "Skill Tree", "Quest Log",
        "Press any button to start.", "Are you sure you want to quit?", "Your progress will be saved automatically.",
        "You have discovered a new area.", "Not enough mana.", "The door is locked.", "Return to the village elder.",
        "Defeat the guardian of the ancient temple.", "Collect five wolf pelts and bring them to the hunter.",
        "I never thought I would see you again, old friend.",
        "We have to leave before the storm reaches the harbor, or we will be trapped here for days.",
        "The king's soldiers are searching every house in the lower district.",
        "If you help me find my brother, I will tell you everything I know about the cult.",
        "Increases fire damage by 15% for 10 seconds.", "Equip a weapon to begin the training.",
        "This item cannot be sold.", "Fast travel is unavailable while enemies are nearby.",
        "Your companion approves of this decision.", "Hold the left trigger to aim and release to throw.",
        "Something is moving in the darkness behind the old mill.",
        "The merchant will only trade with those who have earned the guild's trust.",
        "Checkpoint reached.", "Difficulty can be changed at any time from the settings menu.",
        "You feel a strange presence watching you from the forest.",
        "Stay close to me and don't make a sound until we are past the guards.",
        "A powerful enemy approaches.", "Level up! You gained two skill points.",
        "Do you want to overwrite the existing save file?",
        "The bridge collapsed years ago, so we'll have to find another way across the river.",
        "Thank you, traveler. The village owes you a great debt.",
        "Recommended level: 25", "Talk to the blacksmith about repairing your armor.",
    ];

    private static async Task<int> BenchAsync(StringBuilder sb)
    {
        var local = new Translation.MarianTranslator();
        var w = System.Diagnostics.Stopwatch.StartNew();
        await local.WarmUpAsync();
        sb.AppendLine($"Model yükleme: {w.ElapsedMilliseconds} ms ({local.DisplayName}, hızlı çözücü: {(local.FastDecoder ? "açık" : "kapalı")}, sabit çözücü: {(local.StaticDecoder ? "açık" : "kapalı")})");
        w.Restart();
        var one = await local.TranslateAsync(["Hello there, how are you?"], TranslationContext.Default, CancellationToken.None);
        sb.AppendLine($"Isınma çevirisi: {w.ElapsedMilliseconds} ms → {one[0]}");
        IReadOnlyList<string> first = [];
        var full = new List<long>();
        var single = new List<long>();
        for (int rep = 0; rep < 4; rep++)
        {
            w.Restart();
            var r = await local.TranslateAsync(BenchSentences, TranslationContext.Default, CancellationToken.None);
            full.Add(w.ElapsedMilliseconds);
            if (rep == 0) first = r;
            foreach (var s in new[] { BenchSentences[17], BenchSentences[20], BenchSentences[4] })
            {
                w.Restart();
                await local.TranslateAsync([s], TranslationContext.Default, CancellationToken.None);
                single.Add(w.ElapsedMilliseconds);
            }
        }
        {
            var D = typeof(Translation.MarianTranslator.Diag);
            Translation.MarianTranslator.Diag.Encoder = Translation.MarianTranslator.Diag.Decoder = Translation.MarianTranslator.Diag.Steps = 0;
            foreach (var s in new[] { "Continue", BenchSentences[17], BenchSentences[18] })
            {
                Translation.MarianTranslator.Diag.Encoder = Translation.MarianTranslator.Diag.Decoder = Translation.MarianTranslator.Diag.Steps = 0;
                w.Restart();
                await local.TranslateAsync([s], TranslationContext.Default, CancellationToken.None);
                double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                sb.AppendLine($"Ayrıntı '{s[..Math.Min(20, s.Length)]}': toplam {w.ElapsedMilliseconds} ms, kodlayıcı {Translation.MarianTranslator.Diag.Encoder * f:0} ms, çözücü {Translation.MarianTranslator.Diag.Decoder * f:0} ms / {Translation.MarianTranslator.Diag.Steps} adım");
            }
        }
        sb.AppendLine($"40 cümle: {string.Join(" / ", full)} ms (ortanca {full.Order().ElementAt(full.Count / 2)} ms)");
        sb.AppendLine($"Tek cümle: {string.Join(" / ", single)} ms (ortanca {single.Order().ElementAt(single.Count / 2)} ms)");
        for (int i = 0; i < BenchSentences.Length; i++) sb.AppendLine($"  {BenchSentences[i]}\n    → {first[i]}");
        return 0;
    }

    private static async Task<int> RunAsync(string[] args, Func<string, string, string> arg, StringBuilder sb)
    {
        if (args.Contains("--bench")) return await BenchAsync(sb);
        Frame frame;
        var image = arg("--image", "");
        if (image.Length > 0)
        {
            var decoder = BitmapDecoder.Create(new Uri(Path.GetFullPath(image)), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var src = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
            var pixels = new byte[src.PixelWidth * src.PixelHeight * 4];
            src.CopyPixels(pixels, src.PixelWidth * 4, 0);
            frame = new Frame(src.PixelWidth, src.PixelHeight, pixels);
        }
        else
        {
            var m = ScreenCapture.Monitors()[0];
            frame = ScreenCapture.CaptureScreen(m.Bounds);
        }
        sb.AppendLine($"Kare: {frame.Width}x{frame.Height}");

        var region = arg("--region", "");
        if (region.Length > 0)
        {
            var p = region.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            frame = frame.Crop(new TextBox(p[0], p[1], p[2], p[3]));
            sb.AppendLine($"Bölge: {frame.Width}x{frame.Height}");
        }

        IOcrEngine ocr;
        var paddle = new PaddleOcr();
        if (args.Contains("--paddle"))
        {
            if (!PaddleOcr.ModelsPresent())
                await PaddleOcr.DownloadAsync(new Progress<string>(s => sb.AppendLine(s)), CancellationToken.None);
            if (!paddle.TryLoad(!args.Contains("--cpu"), out var err)) throw new InvalidOperationException(err);
            ocr = paddle;
        }
        else
        {
            ocr = WindowsOcr.Create(arg("--lang", "")) ?? throw new InvalidOperationException("OCR dili yok");
        }
        sb.AppendLine("OCR: " + ocr.Name);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var reading = await ocr.ReadAsync(frame, CancellationToken.None);
        sb.AppendLine($"OCR süresi: {sw.ElapsedMilliseconds} ms, {reading.Lines.Count} satır");
        // İkinci okuma (ısınmış) süresi
        sw.Restart();
        await ocr.ReadAsync(frame, CancellationToken.None);
        sb.AppendLine($"OCR ikinci okuma: {sw.ElapsedMilliseconds} ms");
        foreach (var l in reading.Lines)
            sb.AppendLine($"  [{l.Box.Left:F3},{l.Box.Top:F3},{l.Box.Right:F3},{l.Box.Bottom:F3}] {l.Text}");

        var groups = ScreenGrouper.Group(reading);
        sb.AppendLine($"Gruplar: {groups.Count}");

        var engineName = arg("--engine", "mymemory").ToLowerInvariant();
        var settings = SettingsStore.Load();
        settings.MainEngine = engineName switch { "gemini" => EngineKind.Gemini, "local" => EngineKind.LocalGpu, "ollama" => EngineKind.Ollama, "google" => EngineKind.GoogleFree, _ => EngineKind.MyMemory };
        settings.HybridEnabled = false;
        var options = new TranslatorOptions
        {
            GeminiApiKey = Secrets.Unprotect(settings.GeminiApiKeyProtected),
            GeminiModel = settings.GeminiModel,
            OllamaUrl = settings.OllamaUrl,
            OllamaModel = arg("--model", settings.OllamaModel),
        };
        var gemini = new GeminiTranslator(() => options) { Log = m => sb.AppendLine("GEMINI: " + m) };
        if (engineName == "gemini")
        {
            try { sb.AppendLine("Gemini modelleri: " + string.Join(", ", await gemini.ListModelsAsync(CancellationToken.None))); }
            catch (Exception e) { sb.AppendLine("Gemini modelleri alınamadı: " + e.Message); }
        }
        var local = new Translation.MarianTranslator();
        if (engineName == "local")
        {
            var gpu = Native.GpuAdapters.Best();
            sb.AppendLine("Ekran kartları: " + string.Join(" | ", Native.GpuAdapters.List().Select(a => $"{a.Index}:{a.Name} {a.DedicatedMemory / 1048576} MB")));
            sb.AppendLine("Seçilen: " + (gpu?.Name ?? "yok"));
            var w = System.Diagnostics.Stopwatch.StartNew();
            await local.WarmUpAsync();
            sb.AppendLine($"Model yükleme: {w.ElapsedMilliseconds} ms ({local.DisplayName})");
            w.Restart();
            var one = await local.TranslateAsync(["Hello there, how are you?"], TranslationContext.Default, CancellationToken.None);
            sb.AppendLine($"Isınma çevirisi: {w.ElapsedMilliseconds} ms → {one[0]}");
        }
        var engines = new ITranslator[] { gemini, local, new OllamaTranslator(() => options), new GoogleFreeTranslator(), new MyMemoryTranslator(() => options) };
        var service = new TranslationService(() => settings, engines, new TranslationCache(persist: false), new PackLibrary());
        service.Status += s => sb.AppendLine("DURUM: " + s);
        var flat = groups.SelectMany(g => g.Paragraphs).ToList();
        sw.Restart();
        var results = await service.TranslateAsync(flat, null, CancellationToken.None);
        sb.AppendLine($"Çeviri süresi: {sw.ElapsedMilliseconds} ms ({engineName})");
        if (engineName == "local")
            for (int rep = 0; rep < 3; rep++)
            {
                sw.Restart();
                await local.TranslateAsync(flat, TranslationContext.Default, CancellationToken.None);
                sb.AppendLine($"Tekrar {rep + 1}: {flat.Count} satır {sw.ElapsedMilliseconds} ms");
                sw.Restart();
                await local.TranslateAsync([flat[^1]], TranslationContext.Default, CancellationToken.None);
                sb.AppendLine($"Tek satır: {sw.ElapsedMilliseconds} ms");
            }
        foreach (var r in results)
            sb.AppendLine($"  {r.Origin,-9} {r.Source}\n            → {r.Translation}");
        paddle.Dispose();
        return 0;
    }
}
