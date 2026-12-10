#if DEBUG
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OyunCevirmen.Core.Settings;
using TextBox = OyunCevirmen.Core.Text.TextBox;

namespace OyunCevirmen.App.Services;

/// <summary>
/// Yalnızca geliştirme: OyunCevirmen.exe --livetest sonuc.txt
/// Altyazısı değişen sahte bir "oyun penceresi" açar, kaynağı o pencere yapar, canlı altyazıyı (F10) ve tek seferlik
/// ekran çevirisini (F9) gerçek akışla çalıştırır, olanları dosyaya yazar. Ayar dosyası değiştirilmez.
/// </summary>
public static class LiveTest
{
    private const string WindowTitle = "OC Canli Test Penceresi";

    /// <summary>Ayrı süreçte çalışan sahte oyun penceresi; altyazısı zamanla değişir, 25 sn sonra kapanır.</summary>
    public static int FakeGame()
    {
        var app = new Application();
        app.Startup += async (_, _) =>
        {
            var subtitle = new TextBlock
            {
                Foreground = Brushes.White, FontSize = 34, FontFamily = new FontFamily("Segoe UI"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 70), TextAlignment = TextAlignment.Center,
            };
            var title = new TextBlock
            {
                Text = "CHAPTER III — THE RIDGE", Foreground = new SolidColorBrush(Color.FromRgb(240, 220, 170)), FontSize = 28,
                FontWeight = FontWeights.Bold, Margin = new Thickness(40, 30, 0, 0),
            };
            var grid = new Grid { Background = new LinearGradientBrush(Color.FromRgb(36, 44, 60), Color.FromRgb(28, 48, 34), 90) };
            grid.Children.Add(title);
            grid.Children.Add(subtitle);
            var w = new Window { Title = WindowTitle, Width = 1280, Height = 720, Left = 60, Top = 60, Content = grid, ShowActivated = false };
            w.Show();
            (string Text, int Ms)[] script =
            [
                ("Hold on, partner. We've got company.", 5000),
                ("Get to the wagon before they see us!", 4000),
                ("Arthur, keep your eyes on the ridge to the north.", 4000),
                ("", 4000),
                ("Press E to open the gate.", 8000),
            ];
            foreach (var (text, ms) in script)
            {
                subtitle.Text = text;
                await Task.Delay(ms);
            }
            app.Shutdown();
        };
        return app.Run();
    }

    /// <summary>--regiontest sonuc.txt: bölge seçiciyi gerçek akışla açar, pencerenin yerini/boyutunu yazar, kapatır.</summary>
    public static int RegionTest(string[] args)
    {
        int i = Array.IndexOf(args, "--regiontest");
        var outPath = i + 1 < args.Length ? args[i + 1] : "regiontest.txt";
        var log = new StringBuilder();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            AppController? c = null;
            try
            {
                c = new AppController(app.Dispatcher) { QuietStart = true };
                c.Initialize();
                c.StatusChanged += m => log.AppendLine("DURUM: " + m);
                var target = c.ResolveTarget(out var err);
                log.AppendLine($"Hedef: {target?.Name} {target?.Bounds.Left},{target?.Bounds.Top},{target?.Bounds.Width}x{target?.Bounds.Height} {err}");
                _ = app.Dispatcher.InvokeAsync(async () =>
                {
                    await Task.Delay(2500);
                    foreach (Window w in app.Windows)
                    {
                        if (w is not Overlay.RegionSelectWindow r) continue;
                        var h = new System.Windows.Interop.WindowInteropHelper(r).Handle;
                        Native.Win32.GetWindowRect(h, out var rc);
                        log.AppendLine($"Seçici: görünür={r.IsVisible} etkin={r.IsActive} durum={r.WindowState} wpf={r.ActualWidth:0}x{r.ActualHeight:0} hwnd={rc.Left},{rc.Top},{rc.Width}x{rc.Height} ikonik={Native.Win32.IsIconic(h)}");
                        r.Close();
                    }
                });
                await c.SelectRegionAsync();
                log.AppendLine("Seçim penceresi kapandı.");
            }
            catch (Exception e) { log.AppendLine("HATA: " + e); }
            finally
            {
                c?.Dispose();
                File.WriteAllText(outPath, log.ToString(), new UTF8Encoding(false));
                app.Shutdown();
            }
        };
        return app.Run();
    }

    /// <summary>
    /// --overlaytest klasör: katmanı ekran görüntüsünde görünür yapıp önce örnek çeviriyi, sonra gerçek sürekli tam ekran
    /// çevirisini ekranın fotoğrafıyla kaydeder. Katman gerçekten ekrana çiziyor mu, nereye çiziyor, böyle görülür.
    /// </summary>
    public static int OverlayTest(string[] args)
    {
        int i = Array.IndexOf(args, "--overlaytest");
        var dir = i + 1 < args.Length ? args[i + 1] : ".";
        Directory.CreateDirectory(dir);
        var log = new StringBuilder();
        var sw = Stopwatch.StartNew();
        void Log(string s) { lock (log) log.AppendLine($"[{sw.Elapsed.TotalSeconds,5:0.0}s] {s}"); }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            AppController? c = null;
            try
            {
                c = new AppController(app.Dispatcher) { QuietStart = true };
                c.Initialize();
                c.TranslationChanged += () => Log($"ÇEVİRİ: {c.LastSource}  →  {c.LastTranslation}");
                c.LiveTrace += m => Log("izleme: " + m);
                var screen = c.DefaultTarget().Bounds;
                // Parsec'in gördüğü gibi: katman otomatik moda göre yakalamada görünür ya da gizli; test buna dokunmaz.
                Log($"Yayın programı: {AppController.RunningStreamingApp() ?? "yok"}; katman yayında görünür: {!c.Overlay.ExcludedFromCapture}");
                async Task Shot(string name)
                {
                    await Task.Delay(200);
                    var f = Capture.ScreenCapture.CaptureScreen(screen);
                    Log($"{name}: son okuma yolu: {c.LastCaptureMode}");
                    var bmp = BitmapSource.Create(f.Width, f.Height, 96, 96, PixelFormats.Bgra32, null, f.Pixels, f.Stride);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(bmp));
                    using var fs = File.Create(System.IO.Path.Combine(dir, name));
                    enc.Save(fs);
                    Log($"{name}: {c.Overlay.Describe()}");
                }

                await Task.Delay(1000);
                Log("Katman: " + c.Overlay.Describe());
                c.ShowSample();
                await Task.Delay(1000);
                await Shot("1-ornek.png");
                c.ClearScreen();

                c.Settings.ScreenContinuous = true;
                await c.ToggleScreenAsync();
                Log($"Sürekli tam ekran açık: {c.LiveScreenRunning}");
                for (int k = 0; k < 10; k++)
                {
                    await Task.Delay(3000);
                    Log($"durum: {c.Overlay.Describe()}  motor hatası: {c.Translation.LastError}");
                    if (k == 2) await Shot("2-tam-ekran.png");
                }
                await Shot("3-tam-ekran-30sn.png");
                await c.ToggleScreenAsync();
            }
            catch (Exception e) { Log("HATA: " + e); }
            finally
            {
                c?.Dispose();
                File.WriteAllText(System.IO.Path.Combine(dir, "sonuc.txt"), log.ToString(), new UTF8Encoding(false));
                app.Shutdown();
            }
        };
        return app.Run();
    }

    public static int Run(string[] args)
    {
        int i = Array.IndexOf(args, "--livetest");
        var outPath = i + 1 < args.Length ? args[i + 1] : "livetest.txt";
        var log = new StringBuilder();
        var sw = Stopwatch.StartNew();
        void Log(string s) { lock (log) log.AppendLine($"[{sw.Elapsed.TotalSeconds,5:0.0}s] {s}"); }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            AppController? c = null;
            Process? game = null;
            try
            {
                c = new AppController(app.Dispatcher);
                c.Initialize();
                c.StatusChanged += m => Log("DURUM: " + m);
                c.TranslationChanged += () => Log($"ÇEVİRİ: {c.LastSource}  →  {c.LastTranslation}");

                game = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--fakegame") { UseShellExecute = false });
                await Task.Delay(1500);
                // Pencere araması kendi exe'mizin pencerelerini atlar; sahte oyun aynı exe olduğu için doğrudan verilir.
                for (int k = 0; k < 20 && game.MainWindowHandle == IntPtr.Zero; k++) { await Task.Delay(100); game.Refresh(); }
                c.PinWindowForTest(WindowTitle, game.MainWindowHandle);

                var s = c.Settings;
                s.Source = CaptureSourceKind.Window;
                s.WindowTitle = WindowTitle;
                s.ActiveProfile.WindowTitle = null;
                s.ActiveProfile.Region = null;
                s.Region = new TextBox(0.05, 0.62, 0.95, 0.98);
                s.Placement = SubtitlePlacement.CoverRegion;

                // Sahte oyun: 0-5 sn satır 1, 5-9 satır 2, 9-13 satır 3, 13-17 boş, 17-25 "Press E..." (açılıştan itibaren).
                Log("Canlı altyazı başlıyor (F10)");
                c.StartLive();
                await Task.Delay(14500);
                Log("Paylaşılan durum (ikinci ekran /api/durum): " + JsonSerializer.Serialize(c.Hub.Snapshot()));
                await Task.Delay(1500);
                c.StopLive();
                await Task.Delay(1500);
                Log("Sürekli tam ekran çevirisi (F9, ScreenContinuous)");
                s.ScreenContinuous = true;
                await c.ToggleScreenAsync();
                Log($"Açık mı: {c.LiveScreenRunning}");
                await Task.Delay(5000);
                Log($"Katmandaki kutular: {string.Join(", ", c.Overlay.ItemIds)}");
                await c.ToggleScreenAsync();
                Log($"F9 ile kapandı mı: {!c.LiveScreenRunning}; kalan kutular: {string.Join(", ", c.Overlay.ItemIds)}");
            }
            catch (Exception e) { Log("HATA: " + e); }
            finally
            {
                c?.Dispose();
                try { game?.Kill(); } catch { }
                File.WriteAllText(outPath, log.ToString(), new UTF8Encoding(false));
                app.Shutdown();
            }
        };
        return app.Run();
    }
}
#endif
