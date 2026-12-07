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

    private static async Task<int> RunAsync(string[] args, Func<string, string, string> arg, StringBuilder sb)
    {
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
        settings.MainEngine = engineName switch { "gemini" => EngineKind.Gemini, "ollama" => EngineKind.Ollama, "google" => EngineKind.GoogleFree, _ => EngineKind.MyMemory };
        settings.HybridEnabled = false;
        var options = new TranslatorOptions
        {
            GeminiApiKey = Secrets.Unprotect(settings.GeminiApiKeyProtected),
            GeminiModel = settings.GeminiModel,
            OllamaUrl = settings.OllamaUrl,
            OllamaModel = arg("--model", settings.OllamaModel),
        };
        var engines = new ITranslator[] { new GeminiTranslator(() => options), new OllamaTranslator(() => options), new GoogleFreeTranslator(), new MyMemoryTranslator(() => options) };
        var service = new TranslationService(() => settings, engines, new TranslationCache(persist: false), new PackLibrary());
        service.Status += s => sb.AppendLine("DURUM: " + s);
        var flat = groups.SelectMany(g => g.Paragraphs).ToList();
        sw.Restart();
        var results = await service.TranslateAsync(flat, null, CancellationToken.None);
        sb.AppendLine($"Çeviri süresi: {sw.ElapsedMilliseconds} ms ({engineName})");
        foreach (var r in results)
            sb.AppendLine($"  {r.Origin,-9} {r.Source}\n            → {r.Translation}");
        paddle.Dispose();
        return 0;
    }
}
