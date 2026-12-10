using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OyunCevirmen.App.Capture;
using TextBox = OyunCevirmen.Core.Text.TextBox;

namespace OyunCevirmen.App.Services;

/// <summary>
/// Sınama: <c>OyunCevirmen.exe --phonetest &lt;kare.png&gt; &lt;klasör&gt; [sol üst sağ alt]</c>. Karedeki telefon alanını
/// gerçek OCR ve çeviri motorlarıyla okur, telefon penceresinde gösterir; pencereyi telefon-pencere.png olarak,
/// satırları sonuc.txt'ye yazar ve kapanır. Ayarlar kaydedilmez.
/// </summary>
public static class PhoneTest
{
    public static int Run(string[] args)
    {
        var rest = args.SkipWhile(a => a != "--phonetest").Skip(1).ToArray();
        if (rest.Length < 2) return 2;
        var png = Path.GetFullPath(rest[0]);
        var dir = Path.GetFullPath(rest[1]);
        var box = rest.Length >= 6
            ? new TextBox(D(rest[2]), D(rest[3]), D(rest[4]), D(rest[5]))
            : new TextBox(0.59, 0.21, 0.80, 0.86);
        Directory.CreateDirectory(dir);
        var report = Path.Combine(dir, "sonuc.txt");
        File.WriteAllText(report, "");
        void Write(string s) => File.AppendAllText(report, $"[{DateTime.Now:HH:mm:ss}] {s}{Environment.NewLine}");
        int code = 0;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                var c = new AppController(app.Dispatcher) { QuietStart = true };
                c.Initialize();
                c.SaveSettingsDisabled = true;
                if (c.Settings.Ocr == Core.Settings.OcrEngineKind.Paddle) c.EnsurePaddleModels();
                var bmp = new FormatConvertedBitmap(new BitmapImage(new Uri(png)), PixelFormats.Bgra32, null, 0);
                var pixels = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
                bmp.CopyPixels(pixels, bmp.PixelWidth * 4, 0);
                var frame = new Frame(bmp.PixelWidth, bmp.PixelHeight, pixels).Crop(box);
                Write($"alan: {frame.Width}x{frame.Height}, OCR: {c.Settings.Ocr}");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var lines = await c.PhoneOnceAsync(frame);
                Write($"okuma + çeviri: {sw.ElapsedMilliseconds} ms, {lines.Count} mesaj");
                foreach (var l in lines) Write($"  [{l.Sender}] EN: {l.Source}{Environment.NewLine}           TR: {l.Turkish ?? "(çevrilmedi)"}");
                var w = new Overlay.PhoneWindow(c) { Left = 40, Top = 40, ShowActivated = false };
                w.Show();
                w.OnLines(lines);
                await Task.Delay(800);
                var rtb = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                rtb.Render((Visual)w.Content);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using (var fs = File.Create(Path.Combine(dir, "telefon-pencere.png"))) enc.Save(fs);
                Write("bitti");
            }
            catch (Exception e)
            {
                Write("HATA: " + e);
                code = 1;
            }
            app.Shutdown(code);
        };
        app.Run();
        return code;
    }

    private static double D(string s) => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
}
