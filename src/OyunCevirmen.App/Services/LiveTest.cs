#if DEBUG
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
                Log("Ekran çevirisi (F9)");
                await c.ToggleScreenAsync();
                await Task.Delay(2500);
                Log($"Katmandaki kutular: {string.Join(", ", c.Overlay.ItemIds)}");
                c.ClearScreen();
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
