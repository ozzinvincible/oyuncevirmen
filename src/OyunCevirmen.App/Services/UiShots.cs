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
                var c = new AppController(app.Dispatcher);
                c.Initialize();
                AuthService.SessionPath = Path.Combine(Path.GetTempPath(), "oc-uishot.dat");
                c.Access = new AccessManager(c, app.Dispatcher);
                var w = new MainWindow(c) { Left = -3000, Top = 0, ShowActivated = false };
                w.Show();
                await Task.Delay(1500);
                foreach (TabItem t in w.Tabs.Items)
                {
                    w.Tabs.SelectedItem = t;
                    await Task.Delay(700);
                    Save(w, Path.Combine(dir, $"sekme-{t.Tag}.png"));
                }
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
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, width, height));
        }
        rtb.Render(visual);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var f = File.Create(path);
        enc.Save(f);
    }
}
#endif
