#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OyunCevirmen.App.UI;

namespace OyunCevirmen.App.Services;

/// <summary>Yalnızca geliştirme: OyunCevirmen.exe --uishot klasör → her sekmenin ve giriş penceresinin PNG'si.</summary>
public static class UiShots
{
    public static int Run(string[] args)
    {
        int i = Array.IndexOf(args, "--uishot");
        var dir = i + 1 < args.Length ? args[i + 1] : "uishots";
        Directory.CreateDirectory(dir);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                var c = new AppController(app.Dispatcher) { QuietStart = true };
                c.Initialize();
                AuthService.SessionPath = Path.Combine(Path.GetTempPath(), "oc-uishot.dat");
                c.Access = new AccessManager(c, app.Dispatcher);
                c.Settings.SetupWizardDone = true; // sihirbaz aşağıda ayrıca çekilir
                var w = new MainWindow(c) { Left = -3000, Top = 0, ShowActivated = false };
                w.Show();
                await Task.Delay(1500);
                foreach (TabItem t in w.Tabs.Items)
                {
                    w.Tabs.SelectedItem = t;
                    await Task.Delay(1100);
                    Save(w, Path.Combine(dir, $"sekme-{t.Tag}.png"));
                }
                // Görünüm sayfasının alt bölümleri ve hazır altyazı stilleri.
                w.SelectTab("gorunum");
                await Task.Delay(1100);
                w.PresetPanel.BringIntoView();
                await Task.Delay(600);
                Save(w, Path.Combine(dir, "gorunum-stiller.png"));
                w.SubtitleFontBox.BringIntoView();
                await Task.Delay(600);
                Save(w, Path.Combine(dir, "gorunum-yazi.png"));
                StylesSheet(Path.Combine(dir, "altyazi-stilleri.png"));
                // Geçiş animasyonunun ortasından bir kare (sayfa süzülüyor, menü vurgusu kayıyor).
                w.SelectTab("ana");
                await Task.Delay(1100);
                w.SelectTab("ceviri");
                await Task.Delay(90);
                Save(w, Path.Combine(dir, "gecis-ara.png"));
                // Çeviri sayfasının alt kısmı: yerel çeviri ve Ollama kartları.
                await Task.Delay(1100);
                w.OllamaInfo.BringIntoView();
                await Task.Delay(700);
                Save(w, Path.Combine(dir, "ceviri-ollama.png"));
                int oi = Array.IndexOf(args, "--overlay");
                if (oi >= 0 && oi + 1 < args.Length) await OverlayShotAsync(c, args[oi + 1], dir);
                var wizard = new UI.SetupWizard(c) { Left = -3000, Top = 0, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, NoSave = true };
                wizard.Show();
                for (int p = 0; p < 5; p++)
                {
                    wizard.ShowPage(p);
                    await Task.Delay(p == 2 ? 2500 : 700);
                    Save(wizard, Path.Combine(dir, $"sihirbaz-{p + 1}.png"));
                }
                wizard.Close();
                var login = new LoginWindow(new AuthService("https://ornek.supabase.co", "ornek-anahtar-0123456789abcdef"),
                    "30 dakikalık deneme süreniz doldu. Çevirmeye devam etmek için ücretsiz bir hesap oluşturun ya da giriş yapın.", true)
                { Left = -3000, Top = 0, ShowActivated = false, Topmost = false, WindowStartupLocation = WindowStartupLocation.Manual };
                login.Show();
                await Task.Delay(800);
                Save(login, Path.Combine(dir, "giris.png"));
                login.Close();
                w.AllowClose();
                w.Close();
                c.Dispose();
            }
            catch (Exception e) { File.WriteAllText(Path.Combine(dir, "hata.txt"), e.ToString()); }
            app.Shutdown();
        };
        return app.Run();
    }

    /// <summary>Her hazır altyazı stilini açık-koyu bir sahnenin üstünde tek görselde çizer.</summary>
    private static void StylesSheet(string path)
    {
        var panel = new StackPanel
        {
            Width = 1280,
            Background = new LinearGradientBrush(Color.FromRgb(0xD8, 0xC9, 0xA3), Color.FromRgb(0x16, 0x20, 0x29), 0),
        };
        foreach (var (name, style) in Core.Settings.SubtitleStyle.Presets)
        {
            var row = new Grid { Margin = new Thickness(20, 14, 20, 14) };
            row.Children.Add(new TextBlock { Text = name, Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), Padding = new Thickness(6, 2, 6, 2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, FontSize = 13 });
            var b = Overlay.SubtitleVisual.Build(style, "ARTHUR: Acele et, şerif adamları her an burada olabilir!", null, 30, 1000);
            b.HorizontalAlignment = HorizontalAlignment.Center;
            b.Margin = new Thickness(0, 22, 0, 0);
            row.Children.Add(b);
            panel.Children.Add(row);
        }
        panel.Measure(new Size(1280, double.PositiveInfinity));
        panel.Arrange(new Rect(panel.DesiredSize));
        panel.UpdateLayout();
        var rtb = new RenderTargetBitmap(1280, (int)Math.Ceiling(panel.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
        rtb.Render(panel);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    /// <summary>Test görüntüsünü okur, çevirir ve katmanı görüntünün üstüne çizip kaydeder.</summary>
    private static async Task OverlayShotAsync(AppController c, string imagePath, string dir)
    {
        var bmp = new BitmapImage(new Uri(Path.GetFullPath(imagePath)));
        var src = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[src.PixelWidth * src.PixelHeight * 4];
        src.CopyPixels(pixels, src.PixelWidth * 4, 0);
        var frame = new Capture.Frame(src.PixelWidth, src.PixelHeight, pixels);
        var ocr = Ocr.WindowsOcr.Create("") ?? throw new InvalidOperationException("OCR yok");
        var reading = await ocr.ReadAsync(frame, CancellationToken.None);
        var groups = Core.Text.ScreenGrouper.Group(reading);
        File.WriteAllLines(Path.Combine(dir, "okunan.txt"),
            reading.Lines.Select(l => $"satır {l.Box} | {l.Text}")
                .Concat(groups.Select(g => $"grup {g.Box} yükseklik={g.LineHeight:0.0000} | {string.Join(" / ", g.Paragraphs)}")));
        var flat = groups.SelectMany(g => g.Paragraphs).ToList();
        var results = await c.Translation.TranslateAsync(flat, null, CancellationToken.None);

        var overlay = new Overlay.OverlayWindow(() => c.Settings) { ShowActivated = false };
        overlay.Show();
        overlay.SetTarget(new Native.RECT(-30000, 0, -30000 + frame.Width, frame.Height));
        int k = 0;
        string longestSource = "", longestText = "";
        for (int g = 0; g < groups.Count; g++)
        {
            var text = string.Join('\n', groups[g].Paragraphs.Select(_ => results[k++].Translation));
            overlay.AddItem(new Overlay.OverlayItem($"g{g}", text, groups[g].Box, groups[g].LineHeight));
            var source = string.Join(' ', groups[g].Paragraphs);
            if (source.Length > longestSource.Length) (longestSource, longestText) = (source, text.Replace('\n', ' '));
        }
        await Task.Delay(800);
        Composite(overlay, bmp, Path.Combine(dir, "katman-kutular.png"));

        // Altyazı kipi: ekrandaki en uzun metin (genelde diyalog) alt bantta gösterilir.
        overlay.ClearItems();
        overlay.ShowSubtitle(longestText, longestSource, null, 0.035);
        await Task.Delay(800);
        Composite(overlay, bmp, Path.Combine(dir, "katman-altyazi.png"));
        overlay.Close();
    }

    private static void Composite(Window w, BitmapSource background, string path)
    {
        var root = (FrameworkElement)w.Content;
        double width = root.ActualWidth, height = root.ActualHeight;
        var rtb = new RenderTargetBitmap(background.PixelWidth, background.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var rect = new Rect(0, 0, background.PixelWidth, background.PixelHeight);
            dc.DrawImage(background, rect);
            dc.PushTransform(new ScaleTransform(background.PixelWidth / width, background.PixelHeight / height));
            dc.DrawRectangle(Brush(root, width, height), null, new Rect(0, 0, width, height));
            dc.Pop();
        }
        rtb.Render(visual);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var f = File.Create(path);
        enc.Save(f);
    }

    private static VisualBrush Brush(FrameworkElement root, double width, double height) => new(root)
    {
        Viewbox = new Rect(0, 0, width, height),
        ViewboxUnits = BrushMappingMode.Absolute,
        Stretch = Stretch.Fill,
    };

    private static void Save(Window w, string path)
    {
        var root = (FrameworkElement)w.Content;
        int width = (int)Math.Ceiling(root.ActualWidth), height = (int)Math.Ceiling(root.ActualHeight);
        var dpi = VisualTreeHelper.GetDpi(root);
        var rtb = new RenderTargetBitmap((int)(width * dpi.DpiScaleX), (int)(height * dpi.DpiScaleY), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), null, new Rect(0, 0, width, height));
            dc.DrawRectangle(Brush(root, width, height), null, new Rect(0, 0, width, height));
        }
        rtb.Render(visual);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var f = File.Create(path);
        enc.Save(f);
    }
}
#endif
