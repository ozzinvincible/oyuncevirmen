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
        // --scale 2: görüntüler iki kat çözünürlükte; --size 1400x950: ana pencere boyutu (site görselleri için).
        int si = Array.IndexOf(args, "--scale");
        if (si >= 0 && si + 1 < args.Length && double.TryParse(args[si + 1], System.Globalization.CultureInfo.InvariantCulture, out var sc)) Scale = sc;
        int zi = Array.IndexOf(args, "--size");
        (double W, double H)? size = null;
        if (zi >= 0 && zi + 1 < args.Length && args[zi + 1].Split('x') is [var sw, var sh] && double.TryParse(sw, out var ww) && double.TryParse(sh, out var hh)) size = (ww, hh);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                var c = new AppController(app.Dispatcher) { QuietStart = true };
                c.Initialize();
                UI.ThemeManager.Apply(OyunCevirmen.Core.Settings.Themes.All[0]);
                AuthService.SessionPath = Path.Combine(Path.GetTempPath(), "oc-uishot.dat");
                c.Access = new AccessManager(c, app.Dispatcher);
                c.Settings.SetupWizardDone = true; // sihirbaz aşağıda ayrıca çekilir
                // Örnek sahnedeki (docs/tasarim/sahne.png) diyalog kutusu: konuşan adı (MIRA) dahil tamamı okunan alanda.
                // Yalnız bellekte; ayar dosyasına yazılmaz.
                c.Settings.Region = new Core.Text.TextBox(0.125, 0.66, 0.875, 0.9);
                c.Settings.ActiveProfile.Region = null;
                var w = new MainWindow(c) { Left = -3000, Top = 0, ShowActivated = false };
                if (size is { } z) { w.Width = z.W; w.Height = z.H; }
                w.Show();
                await Task.Delay(1500);
                c.Counter.SetPreview(12, 57);
                foreach (TabItem t in w.Tabs.Items)
                {
                    w.Tabs.SelectedItem = t;
                    await Task.Delay(1100);
                    Save(w, Path.Combine(dir, $"sekme-{t.Tag}.png"));
                }
                // Kaynak sayfası: oyunun canlı görüntüsü üstünde okunacak alan (örnek kareyle).
                int fi = Array.IndexOf(args, "--frame");
                w.SelectTab("kaynak");
                await Task.Delay(1100);
                if (fi >= 0 && fi + 1 < args.Length)
                {
                    var frame = new BitmapImage(new Uri(Path.GetFullPath(args[fi + 1])));
                    frame.Freeze();
                    w.ShowPreviewFrame(frame, "PS Remote Play — 1920×1080");
                }
                w.RegionEdit.BringIntoView();
                await Task.Delay(700);
                Save(w, Path.Combine(dir, "kaynak-canli.png"));
                // Ana sayfa: aynı kare önizlemede.
                w.SelectTab("ana");
                await Task.Delay(1100);
                if (fi >= 0 && fi + 1 < args.Length)
                {
                    var frame = new BitmapImage(new Uri(Path.GetFullPath(args[fi + 1])));
                    frame.Freeze();
                    w.ShowPreviewFrame(frame, "PS Remote Play — 1920×1080");
                }
                await Task.Delay(700);
                Save(w, Path.Combine(dir, "ana-canli.png"));
                // Her temada ana sayfa ve tema sayfası (ayar dosyasına yazılmaz).
                foreach (var theme in OyunCevirmen.Core.Settings.Themes.All)
                {
                    UI.ThemeManager.Apply(theme);
                    await Task.Delay(500);
                    File.AppendAllText(Path.Combine(dir, "tema-sekme.txt"), $"{theme.Id}: {(w.Tabs.SelectedItem as TabItem)?.Tag}" + Environment.NewLine);
                    w.SelectTab("ana");
                    await Task.Delay(900);
                    Save(w, Path.Combine(dir, $"tema-{theme.Id}.png"));
                }
                w.SelectTab("tema");
                await Task.Delay(1100);
                Save(w, Path.Combine(dir, "tema-sayfa-codmw4.png"));
                UI.ThemeManager.Apply(OyunCevirmen.Core.Settings.Themes.Preset("gta6"));
                await Task.Delay(500);
                Save(w, Path.Combine(dir, "tema-sayfa-gta6.png"));
                UI.ThemeManager.Apply(OyunCevirmen.Core.Settings.Themes.All[0]);
                // Görüntü yokken: "Nerede oynuyorsun?"
                w.SelectTab("ana");
                await Task.Delay(900);
                w.ShowPreviewEmpty();
                await Task.Delay(500);
                Save(w, Path.Combine(dir, "ana-bos.png"));
                // Çalışan çeviri: düğmesi bütün satırı kaplar.
                foreach (var st in new[] { "yok", "pc", "full", "ps5" })
                {
                    w.DebugStartState = st;
                    w.DebugRefreshHome();
                    w.HomeBtnRegion.BringIntoView();
                    await Task.Delay(600);
                    Save(w, Path.Combine(dir, $"ana-calisan-{st}.png"));
                }
                w.DebugStartState = null;
                w.DebugRefreshHome();
                foreach (var theme in OyunCevirmen.Core.Settings.Themes.All)
                {
                    File.WriteAllBytes(Path.Combine(dir, $"imlec-{theme.Id}.png"), UI.ThemeCursor.Png(theme, 3, false));
                    File.WriteAllBytes(Path.Combine(dir, $"imlec-{theme.Id}-el.png"), UI.ThemeCursor.Png(theme, 3, true));
                }
                // "Nasıl çalışır?" penceresi: her yol açılabilmeli (dublaj anahtarı bunu açar).
                foreach (var path in Enum.GetValues<OyunCevirmen.Core.Help.HelpPath>())
                {
                    var help = new HowItWorksWindow(w, path, "F10", "Ctrl+F10", "Ctrl+F9") { ShowActivated = false };
                    help.Show();
                    await Task.Delay(600);
                    SaveOverlay(w, help, Path.Combine(dir, $"nasil-{path}.png"));
                    if (path == OyunCevirmen.Core.Help.HelpPath.Ps5)
                        for (int st = 1; st < 3; st++)
                        {
                            help.ShowStep(st);
                            await Task.Delay(500);
                            SaveOverlay(w, help, Path.Combine(dir, $"nasil-{path}-{st + 1}.png"));
                        }
                    help.Close();
                }
                // Telefonda / TV'de göster penceresi (örnek adreslerle; sunucu açılmaz).
                foreach (var tv in new[] { false, true })
                {
                    var dev = new UI.ShowOnDeviceWindow(w, tv, new[] { "http://192.168.1.34:8787/ekran", "http://10.0.0.5:8787/ekran" }, null, () => { }, () => { }) { ShowActivated = false };
                    dev.Show();
                    await Task.Delay(500);
                    SaveOverlay(w, dev, Path.Combine(dir, tv ? "goster-tv.png" : "goster-telefon.png"));
                    dev.Close();
                }
                // Görünüm sayfası: ekran haritası ve ayrı altyazı penceresi.
                w.SelectTab("gorunum");
                await Task.Delay(1100);
                w.ScreenMap.BringIntoView();
                await Task.Delay(600);
                Save(w, Path.Combine(dir, "gorunum-ekranlar.png"));
                // Görünüm sayfasının alt bölümleri ve hazır altyazı stilleri.
                w.SelectTab("gorunum");
                await Task.Delay(1100);
                w.PresetPanel.BringIntoView();
                await Task.Delay(600);
                Save(w, Path.Combine(dir, "gorunum-stiller.png"));
                w.SubtitleFontBox.BringIntoView();
                await Task.Delay(600);
                Save(w, Path.Combine(dir, "gorunum-yazi.png"));
                // Karakter adı kartı: örnek karakterlerle (ayar dosyasına yazılmaz; yalnız görüntü).
                c.Settings.Subtitle.SpeakerColors = Core.Settings.SpeakerPalette.Defaults();
                w.LoadSpeakerControls();
                w.SpeakerShow.BringIntoView();
                await Task.Delay(600);
                Save(w, Path.Combine(dir, "gorunum-karakter.png"));
                StylesSheet(Path.Combine(dir, "altyazi-stilleri.png"));
                // Geçiş animasyonunun ortasından bir kare (sayfa süzülüyor, menü vurgusu kayıyor).
                w.SelectTab("ana");
                await Task.Delay(1100);
                w.SelectTab("ceviri");
                await Task.Delay(90);
                Save(w, Path.Combine(dir, "gecis-ara.png"));
                int oi = Array.IndexOf(args, "--overlay");
                if (oi >= 0 && oi + 1 < args.Length) await OverlayShotAsync(c, args[oi + 1], dir);
                var wizard = new UI.SetupWizard(c) { Left = -3000, Top = 0, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, NoSave = true };
                wizard.Show();
                var oldClient = c.Settings.RemotePlay.Client;
                (string Name, bool? Ps5, Core.Settings.Ps5Client? Client, int Page)[] shots =
                [
                    ("1-hosgeldin", null, null, 0), ("2-motor", null, null, 1), ("3-nerede", null, null, 2),
                    ("4-yol", true, null, 3), ("5-eslestir", true, Core.Settings.Ps5Client.BuiltIn, 4),
                    ("6-chiaki", true, Core.Settings.Ps5Client.BuiltIn, 5), ("7-sony", true, Core.Settings.Ps5Client.SonyApp, 6),
                    ("8-kisayol", false, null, 7), ("9-hazir-ps5", true, Core.Settings.Ps5Client.BuiltIn, 8),
                    ("9-hazir-sony", true, Core.Settings.Ps5Client.SonyApp, 8), ("9-hazir-pc", false, null, 8),
                ];
                foreach (var (name, ps5, client, page) in shots)
                {
                    wizard.PreviewChoice(ps5, client, page);
                    await Task.Delay(600);
                    Save(wizard, Path.Combine(dir, $"sihirbaz-{name}.png"));
                }
                c.Settings.RemotePlay.Client = oldClient;
                wizard.Close();
                var login = new LoginWindow(new AuthService("https://ornek.supabase.co", "ornek-anahtar-0123456789abcdef"),
                    "30 dakikalık deneme süreniz doldu. Çevirmeye devam etmek için ücretsiz bir hesap oluşturun ya da giriş yapın.", true)
                { Left = -3000, Top = 0, ShowActivated = false, Topmost = false, WindowStartupLocation = WindowStartupLocation.Manual };
                login.Show();
                await Task.Delay(800);
                Save(login, Path.Combine(dir, "giris.png"));
                login.Close();
                // PS5 için Sony giriş sayfası (WebView2): sayfa gerçekten yükleniyor mu.
                var psn = new UI.PsnLoginWindow { Left = -3000, Top = 0, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
                psn.Show();
                await Task.Delay(9000);
                Save(psn, Path.Combine(dir, "psn-pencere.png"));
                File.WriteAllText(Path.Combine(dir, "psn-giris.txt"), await psn.SnapshotAsync(Path.Combine(dir, "psn-giris.png")));
                psn.Close();
                w.AllowClose();
                w.Close();
                c.Dispose();
            }
            catch (Exception e) { File.WriteAllText(Path.Combine(dir, "hata.txt"), e.ToString()); }
            app.Shutdown();
        };
        return app.Run();
    }

    /// <summary>
    /// PS5 gizli yayın denemesi: --rptest takmaAd ip klasör. Kurulu chiaki-ng'de kayıtlı konsola bağlanır, pencereyi
    /// gizler, okuma kaynağı olarak çözülüp çözülmediğini ve görüntünün alınıp alınmadığını yazar, sonra kapatır.
    /// </summary>
    public static int RemotePlayTest(string[] args)
    {
        int i = Array.IndexOf(args, "--rptest");
        string nick = args[i + 1], host = args[i + 2], dir = args[i + 3];
        Directory.CreateDirectory(dir);
        var log = new System.Text.StringBuilder();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                var c = new AppController(app.Dispatcher) { QuietStart = true };
                c.Initialize();
                await c.RemotePlay.StartWithInstalledChiakiAsync(nick, host, CancellationToken.None);
                log.AppendLine($"durum: {c.RemotePlay.Status} | akış: {c.RemotePlay.Streaming}");
                var hwnd = c.RemotePlay.Window;
                for (int k = 1; k <= 3; k++)
                {
                    await Task.Delay(4000);
                    Native.Win32.GetWindowRect(hwnd, out var wr);
                    var ex = Native.Win32.GetWindowLongPtr(hwnd, Native.Win32.GWL_EXSTYLE).ToInt64();
                    var target = c.ResolveTarget(out var err);
                    log.AppendLine($"[{k}] pencere {wr.Left},{wr.Top} {wr.Width}x{wr.Height} araç={(ex & Native.Win32.WS_EX_TOOLWINDOW) != 0} kaynak={target?.Name} {target?.Bounds.Width}x{target?.Bounds.Height} {err}");
                    if (target is null) continue;
                    var f = Capture.ScreenCapture.Capture(target);
                    long sum = 0;
                    for (int p = 0; p < f.Pixels.Length; p += 4096) sum += f.Pixels[p];
                    log.AppendLine($"    kare {f.Width}x{f.Height} parlaklık örneği {sum}");
                    var bmp = BitmapSource.Create(f.Width, f.Height, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, f.Pixels, f.Stride);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(bmp));
                    using var fs = File.Create(Path.Combine(dir, $"ps5-{k}.png"));
                    enc.Save(fs);
                }
                // Canlı altyazı: gizli pencereden okunup çevriliyor ve altyazı merkezine (ayrı pencere) gidiyor mu.
                c.Settings.Region = new Core.Text.TextBox(0.05, 0.40, 0.95, 0.80);
                c.Settings.ActiveProfile.Region = null;
                c.StartLive();
                for (int k = 0; k < 20 && string.IsNullOrEmpty(c.LastTranslation); k++) await Task.Delay(1000);
                log.AppendLine($"canlı: çalışıyor={c.LiveRunning} yol={c.LastCaptureMode} kaynak='{c.LastSource}' çeviri='{c.LastTranslation}'");
                log.AppendLine($"altyazı merkezi: {System.Text.Json.JsonSerializer.Serialize(c.Hub.Snapshot())}");
                c.StopLive();
                var pids = System.Diagnostics.Process.GetProcessesByName("chiaki").Length;
                c.RemotePlay.Stop();
                await Task.Delay(3000);
                log.AppendLine($"durdurma: chiaki süreç sayısı {pids} -> {System.Diagnostics.Process.GetProcessesByName("chiaki").Length}; {c.RemotePlay.Status}");
                c.Dispose();
            }
            catch (Exception e) { log.AppendLine("HATA: " + e); }
            File.WriteAllText(Path.Combine(dir, "sonuc.txt"), log.ToString());
            app.Shutdown();
        };
        return app.Run();
    }

    /// <summary>
    /// Ortalama denemesi: OyunCevirmen.exe --centertest sonuc.txt. Ana pencereyi, rehber kutusunu ve giriş penceresini
    /// bilerek başka ekrana / kenara konmuş olarak açar; her biri ana ekranın ortasına (rehber: tamamına) geldi mi yazar.
    /// </summary>
    /// <summary>--updatecardtest klasör: ana sayfadaki güncelleme kartı (indiriliyor / hazır) ekran görüntüleri.</summary>
    public static int UpdateCardTest(string[] args)
    {
        int i = Array.IndexOf(args, "--updatecardtest");
        var dir = i + 1 < args.Length ? args[i + 1] : "updatecard";
        Directory.CreateDirectory(dir);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                var c = new AppController(app.Dispatcher) { QuietStart = true };
                c.Initialize();
                AuthService.SessionPath = Path.Combine(Path.GetTempPath(), "oc-uishot.dat");
                UI.ThemeManager.Apply(Core.Settings.Themes.Resolve(c.Settings.Theme));
                c.Access = new AccessManager(c, app.Dispatcher);
                var w = new MainWindow(c) { Left = -3000, Top = 0, ShowActivated = false, Width = 1400, Height = 950 };
                w.Show();
                await Task.Delay(1500);
                if (args.Contains("--oyun") && c.RefreshPacks().FirstOrDefault(p => p.Id.Contains("gta", StringComparison.OrdinalIgnoreCase)) is { } gta)
                {
                    await Task.Run(() => c.Packs.Load(gta.Path, Array.Empty<string>()));
                    typeof(MainWindow).GetMethod("RefreshHome", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(w, null);
                    await Task.Delay(300);
                }
                if (args.Contains("--gizlisifirla"))
                {
                    c.Settings.HideHomePreview = false;
                    c.SaveSettings();
                    app.Shutdown();
                    return;
                }
                if (args.Contains("--gizli"))
                {
                    // Ayarın eski hâli sonunda geri yazılır (pencerede bir yer ayarları kaydedebilir).
                    bool was = c.Settings.HideHomePreview;
                    c.Settings.HideHomePreview = true;
                    var hide = typeof(MainWindow).GetMethod("ApplyHomePreviewHidden", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                    hide.Invoke(w, null);
                    await Task.Delay(400);
                    Save(w, Path.Combine(dir, "gizli-bos.png"));
                    var lines = new[]
                    {
                        ("Jason, where the hell have you been?", "Jason, nerelerdeydin be?"),
                        ("I had to take care of something downtown.", "Şehir merkezinde bir işi halletmem gerekti."),
                        ("Lucia: We need to get out of here before the cops show up.", "Lucia: Polisler gelmeden buradan çıkmamız lazım."),
                        ("Lucia: We need to get out of here before the cops show up.", "Lucia: Polisler gelmeden buradan gitmemiz lazım."),
                        ("Grab the bag and meet me at the car.", "Çantayı al ve arabada buluşalım."),
                    }.Concat(Enumerable.Range(1, 14).Select(k => ($"Line number {k} of a long conversation in the car.", $"Arabadaki uzun konuşmanın {k}. satırı."))).ToArray();
                    foreach (var (en, tr) in lines)
                    {
                        c.Hub.Publish("altyazi", new[] { new Core.Server.SharedItem(en, tr, null, 0.035) });
                        hide.Invoke(w, null);
                        await Task.Delay(150);
                    }
                    await Task.Delay(400);
                    Save(w, Path.Combine(dir, "gizli-diyalog.png"));
                    c.Settings.HideHomePreview = was;
                    c.SaveSettings();
                    app.Shutdown();
                    return;
                }
                if (args.Contains("--yamapopup"))
                {
                    // Ana sayfa (çevrimiçi kutusu, güncelle düğmesi) ve "Hazır Yamaları Güncelle" penceresi.
                    await Task.Delay(3000);
                    typeof(MainWindow).GetMethod("RefreshOnline", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(w, null);
                    // Sayaç sunucusu bu kısa sürede yanıt vermediyse iki satırlı görünüm örnek sayıyla gösterilir.
                    if (w.FindName("OnlineDay") is System.Windows.Controls.TextBlock day && day.Visibility != Visibility.Visible)
                    {
                        day.Text = "24 saatte 160 kişi kullandı";
                        day.Visibility = Visibility.Visible;
                    }
                    await Task.Delay(400);
                    if (args.Contains("--hesapkart") && w.FindName("AccountCard") is System.Windows.Controls.Border card)
                    {
                        card.Visibility = Visibility.Visible;
                        ((System.Windows.Controls.TextBlock)w.FindName("AccountTitle")).Text = "Giriş yapıldı: ornek@gmail.com";
                        ((System.Windows.Controls.TextBlock)w.FindName("AccountDetail")).Text = "Google hesabıyla. Tüm özellikler açık.";
                        ((FrameworkElement)w.FindName("AccountButton")).Visibility = Visibility.Collapsed;
                        ((FrameworkElement)w.FindName("SignOutButton")).Visibility = Visibility.Visible;
                        if (args.Contains("--psnbagli"))
                        {
                            ((System.Windows.Controls.TextBlock)w.FindName("PsnAccountTitle")).Text = "PSN: OrnekOyuncu_34";
                            ((System.Windows.Controls.TextBlock)w.FindName("PsnAccountDetail")).Text = "Oturum anahtarı: ••••••x7Qa2k · etkin · Açık oyun: Grand Theft Auto VI";
                            ((FrameworkElement)w.FindName("PsnAccountButton")).Visibility = Visibility.Collapsed;
                        }
                        await Task.Delay(300);
                    }
                    if (args.Contains("--psnbasari"))
                    {
                        var ok = new UI.PsnSuccessDialog(w, "OrnekOyuncu_34", autoClose: false);
                        ok.Show();
                        await Task.Delay(1800);
                        Save(ok, Path.Combine(dir, "psn-basari.png"));
                        ok.Close();
                    }
                    Save(w, Path.Combine(dir, "anasayfa.png"));
                    if (args.Contains("--havuzdavet"))
                    {
                        var invite = new UI.PoolInviteDialog(w, args.Contains("--bos") ? "" : "Call of Duty");
                        invite.Show();
                        await Task.Delay(500);
                        Save(invite, Path.Combine(dir, "havuz-davet.png"));
                        invite.Close();
                    }
                    if (args.Contains("--zorunlu"))
                    {
                        var forced = new UI.ForcedUpdateDialog(null, "1.0.22", "v1.0.25", 3, null);
                        forced.Show();
                        await Task.Delay(700);
                        Save(forced, Path.Combine(dir, "zorunlu.png"));
                        forced.PreviewProgress(46);
                        await Task.Delay(500);
                        Save(forced, Path.Combine(dir, "zorunlu-indiriliyor.png"));
                        typeof(Window).GetMethod("Close")!.Invoke(forced, null);
                    }
                    if (args.Contains("--psnuyari"))
                    {
                        var notice = new UI.PsnReloginDialog(w);
                        notice.Show();
                        await Task.Delay(500);
                        Save(notice, Path.Combine(dir, "psn-uyari.png"));
                        notice.Close();
                    }
                    var run = UI.PackSyncDialog.RunAsync(w, c);
                    await Task.Delay(200);
                    var dlg = app.Windows.OfType<UI.PackSyncDialog>().First();
                    Save(dlg, Path.Combine(dir, "popup-denetleniyor.png"));
                    await run;
                    await Task.Delay(500);
                    Save(dlg, Path.Combine(dir, "popup-sonuc.png"));
                    dlg.Close();
                    var gta6 = c.AvailablePacks.FirstOrDefault(p => p.Id.Contains("gta-6", StringComparison.OrdinalIgnoreCase));
                    var pick = args.Contains("--secilioyun") ? new UI.PackPickerDialog(w, c.AvailablePacks, null, "Call of Duty", true, "Call of Duty: Black Ops 7") : new UI.PackPickerDialog(w, c.AvailablePacks, gta6?.Path, "GTA 6");
                    pick.Show();
                    await Task.Delay(500);
                    Save(pick, Path.Combine(dir, "yama-sec.png"));
                    pick.Close();
                    if (args.Contains("--ps5sekme"))
                    {
                        w.SelectTab("ps5");
                        await Task.Delay(800);
                        Save(w, Path.Combine(dir, "ps5-sekme.png"));
                    }
                    app.Shutdown();
                    return;
                }
                if (args.Contains("--yamalar"))
                {
                    await c.SyncPacksAsync(manual: true);
                    w.SelectTab("profil");
                    await Task.Delay(800);
                    Save(w, Path.Combine(dir, "yamalar.png"));
                    var btn = (System.Windows.Controls.Button)w.FindName("SyncPacksButton");
                    File.WriteAllText(Path.Combine(dir, "dugme.txt"), $"bg={btn.Background} enabled={btn.IsEnabled} visible={btn.IsVisible} size={btn.ActualWidth}x{btn.ActualHeight} opacity={btn.Opacity}");
                    app.Shutdown();
                    return;
                }
                c.Updater.PreviewForTest("1.0.4", null, announceOnly: true);
                await Task.Delay(500);
                Save(w, Path.Combine(dir, "haber.png"));
                c.Updater.PreviewForTest("1.0.4", 42);
                await Task.Delay(500);
                Save(w, Path.Combine(dir, "indiriliyor.png"));
                c.Updater.PreviewForTest("1.0.4", null);
                await Task.Delay(500);
                Save(w, Path.Combine(dir, "hazir.png"));
            }
            catch (Exception e) { File.WriteAllText(Path.Combine(dir, "hata.txt"), e.ToString()); }
            app.Shutdown();
        };
        return app.Run();
    }

    /// <summary>--updatetest dosya: güncellemenin API'siz yoklamasını ve sürüm listesini gerçek GitHub'dan okur.</summary>
    public static int UpdateSourceTest(string[] args)
    {
        int i = Array.IndexOf(args, "--updatetest");
        var outPath = i + 1 < args.Length ? args[i + 1] : "updatetest.txt";
        var sb = new System.Text.StringBuilder();
        try
        {
            const string repo = "ozzinvincible/oyuncevirmen";
            var tag = Updater.LatestTagAsync(repo).GetAwaiter().GetResult();
            sb.AppendLine($"son etiket: {tag}");
            sb.AppendLine($"1.0.4'ten yeni mi: {Updater.IsNewer(tag ?? "", "1.0.4")}, 1.0.5'ten yeni mi: {Updater.IsNewer(tag ?? "", "1.0.5")}");
            sb.AppendLine($"depo yolu: {Updater.RepoPath("https://github.com/ozzinvincible/oyuncevirmen")}");
            var src = new Velopack.Sources.SimpleWebSource($"https://github.com/{repo}/releases/latest/download/");
            var feed = src.GetReleaseFeed(new TestVelopackLogger(), "OyunCevirmen", "win", null, null).GetAwaiter().GetResult();
            foreach (var a in feed.Assets) sb.AppendLine($"paket: {a.FileName} {a.Version} {a.Type} {a.Size:N0} bayt");
        }
        catch (Exception e) { sb.AppendLine("HATA: " + e); }
        File.WriteAllText(outPath, sb.ToString());
        return 0;
    }

    public static int CenterTest(string[] args)
    {
        int i = Array.IndexOf(args, "--centertest");
        var outPath = i + 1 < args.Length ? args[i + 1] : "centertest.txt";
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            var log = new System.Text.StringBuilder();
            try
            {
                UI.ScreenCenter.Register();
                var area = UI.ScreenCenter.PrimaryWorkArea();
                log.AppendLine($"ana ekran çalışma alanı: {area}");
                string Check(Window w, string name, bool cover = false)
                {
                    var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                    Native.Win32.GetWindowRect(h, out var r);
                    var want = cover ? area : UI.ScreenCenter.CenteredIn(area, r.Width, r.Height);
                    bool ok = Math.Abs(r.Left - want.Left) <= 2 && Math.Abs(r.Top - want.Top) <= 2;
                    return $"{name}: {r}  beklenen {want}  {(ok ? "TAMAM" : "HATALI")}";
                }
                var c = new AppController(app.Dispatcher) { QuietStart = true };
                c.Initialize();
                var main = new UI.MainWindow(c) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -1800, Top = 40, ShowActivated = false };
                main.Show();
                await Task.Delay(1500);
                log.AppendLine(Check(main, "ana pencere (sol ekrana konmuştu)"));
                main.WindowState = WindowState.Minimized;
                await Task.Delay(400);
                main.WindowState = WindowState.Normal;
                await Task.Delay(800);
                log.AppendLine(Check(main, "ana pencere (görev çubuğundan geri açıldı)"));
                var help = new UI.HowItWorksWindow(main, Core.Help.HelpPath.Dubbing, "F10", "Ctrl+F10", "Ctrl+F9", wizard: true) { ShowActivated = false };
                help.Show();
                await Task.Delay(1200);
                log.AppendLine(Check(help, "dublaj rehberi kutusu (ekranı kaplar)", cover: true));
                help.Close();
                var login = new LoginWindow(new AuthService("https://ornek.supabase.co", "ornek-anahtar-0123456789abcdef"), "deneme", false)
                { WindowStartupLocation = WindowStartupLocation.Manual, Left = 3000, Top = 1500, ShowActivated = false, Topmost = false };
                login.Show();
                await Task.Delay(1200);
                log.AppendLine(Check(login, "giriş penceresi (sağ alta konmuştu)"));
                login.Close();
                main.Close();
                c.Dispose();
            }
            catch (Exception e) { log.AppendLine(e.ToString()); }
            File.WriteAllText(outPath, log.ToString());
            app.Shutdown();
        };
        return app.Run();
    }

    /// <summary>
    /// Ayrı altyazı penceresi denemesi: varsayılan yere (kasa ekranı / ikinci monitör) açılır mı, altyazıyı çizer mi,
    /// başka DPI'lı ekrana taşınınca boyutu korunur mu. Sonuç klasördeki sonuc.txt ve PNG'lere yazılır.
    /// </summary>
    public static int SubtitleWindowTest(string[] args)
    {
        int i = Array.IndexOf(args, "--subwintest");
        var dir = i + 1 < args.Length ? args[i + 1] : "subwintest";
        Directory.CreateDirectory(dir);
        // --scale 2: görüntüler iki kat çözünürlükte; --size 1400x950: ana pencere boyutu (site görselleri için).
        int si = Array.IndexOf(args, "--scale");
        if (si >= 0 && si + 1 < args.Length && double.TryParse(args[si + 1], System.Globalization.CultureInfo.InvariantCulture, out var sc)) Scale = sc;
        int zi = Array.IndexOf(args, "--size");
        (double W, double H)? size = null;
        if (zi >= 0 && zi + 1 < args.Length && args[zi + 1].Split('x') is [var sw, var sh] && double.TryParse(sw, out var ww) && double.TryParse(sh, out var hh)) size = (ww, hh);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            var log = new System.Text.StringBuilder();
            try
            {
                var c = new AppController(app.Dispatcher) { QuietStart = true };
                c.Initialize();
                foreach (var m in Capture.ScreenCapture.Monitors()) log.AppendLine($"monitör: {m.Name} @ {m.Bounds}");
                c.Settings.SubtitleWindow = new Core.Settings.SubtitleWindowSettings { Enabled = true, FontSize = 69, BackgroundOpacity = 85 };
                // Kullanıcının seçtiği türden bir stil: kalın, siyah dış çizgi, gölge, konuşan adı mavi.
                c.Settings.Subtitle = new Core.Settings.SubtitleStyle { Scale = 1.85, BackgroundOpacity = 0, Weight = Core.Settings.SubtitleWeight.Bold, Outline = 3, Shadow = true, ColorSpeaker = true, SpeakerColor = "#9AD7FF", Corner = 0 };
                c.ApplySubtitleWindow();
                await Task.Delay(900);
                var win = c.SubtitleWin!;
                var hwnd = new System.Windows.Interop.WindowInteropHelper(win).Handle;
                Native.Win32.GetWindowRect(hwnd, out var r1);
                log.AppendLine($"varsayılan yer: {Overlay.SubtitleWindow.DefaultPlacement()}  pencere: {r1}");
                log.AppendLine($"çeviri kapalıyken görünür mü: {win.ContentVisible} (beklenen False)");
                c.Hub.Publish("altyazi", new[] { new Core.Server.SharedItem("Hold on, the sheriff is coming.", "Dayan, şerif geliyor. Atlara binin ve kasabadan hemen çıkın!", null, 0.035) });
                await Task.Delay(500);
                c.Hub.Publish("altyazi", new[] { new Core.Server.SharedItem("Arthur: We ride at dawn.", "Arthur: Şafakta yola çıkıyoruz, herkes atına binsin ve silahlarını hazırlasın.", null, 0.035) });
                await Task.Delay(600);
                log.AppendLine($"altyazı gelince görünür mü: {win.ContentVisible} (beklenen True)");
                Save(win, Path.Combine(dir, "altyazi-penceresi.png"));
                // Ayarlardaki önizleme: pencerenin küçültülmüş birebir kopyası olmalı.
                var mw = new MainWindow(c) { Left = -3000, Top = 0, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
                mw.Show();
                await Task.Delay(1200);
                mw.SelectTab("gorunum");
                await Task.Delay(1200);
                mw.SubPreviewArea.BringIntoView();
                await Task.Delay(700);
                Save(mw, Path.Combine(dir, "ayar-onizleme.png"));
                mw.Close();
                // Ana ekranın altına taşı (farklı DPI): boyut korunmalı.
                var p = Capture.ScreenCapture.Monitors()[0].Bounds;
                var s = c.Settings.SubtitleWindow;
                (s.X, s.Y, s.Width, s.Height) = (p.Left + p.Width / 5, p.Bottom - 300, p.Width * 3 / 5, 220);
                win.ApplyPlacement();
                await Task.Delay(900);
                Native.Win32.GetWindowRect(hwnd, out var r2);
                log.AppendLine($"ana ekrana taşındı: istenen {s.X},{s.Y} {s.Width}x{s.Height}  pencere: {r2}");
                win.SetEditing(true);
                await Task.Delay(500);
                Save(win, Path.Combine(dir, "altyazi-penceresi-tasima.png"));
                c.Hub.Clear();
                win.SetEditing(false);
                await Task.Delay(300);
                log.AppendLine($"altyazı bitip kilitlenince görünür mü: {win.ContentVisible} (beklenen False)");
                win.ShowSample("Örnek", "Sample", TimeSpan.FromSeconds(1));
                log.AppendLine($"örnek gösterilince görünür mü: {win.ContentVisible} (beklenen True)");
                await Task.Delay(1400);
                log.AppendLine($"örnek bitince görünür mü: {win.ContentVisible} (beklenen False)");
                c.Dispose();
            }
            catch (Exception e) { log.AppendLine(e.ToString()); }
            File.WriteAllText(Path.Combine(dir, "sonuc.txt"), log.ToString());
            app.Shutdown();
        };
        return app.Run();
    }

    /// <summary>--packsynctest klasör: yama deposundan klasöre iki kez eşitler (ikincisi "güncel" demeli), sonucu yazar.</summary>
    public static int PackSyncTest(string[] args)
    {
        int i = Array.IndexOf(args, "--packsynctest");
        var dir = i + 1 < args.Length ? args[i + 1] : "yama-deneme";
        var sb = new System.Text.StringBuilder();
        try
        {
            var store = new PackStore(dir);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var r1 = store.SyncAsync(null, CancellationToken.None).GetAwaiter().GetResult();
            sb.AppendLine($"1. eşitleme ({clock.ElapsedMilliseconds} ms): ok={r1.Ok} yeni={r1.Added.Count} güncellenen={r1.Updated.Count} :: {r1.Message}");
            clock.Restart();
            var r2 = store.SyncAsync(null, CancellationToken.None).GetAwaiter().GetResult();
            sb.AppendLine($"2. eşitleme ({clock.ElapsedMilliseconds} ms): ok={r2.Ok} değişti={r2.Changed} :: {r2.Message}");
            foreach (var p in Core.Translation.PackCatalog.Scan([(dir, "deneme")]))
                sb.AppendLine($"  {p.Id} | {p.Title} | {p.SizeText}");
        }
        catch (Exception e) { sb.AppendLine("HATA: " + e); }
        File.WriteAllText(Path.Combine(dir, "sonuc.txt"), sb.ToString());
        return 0;
    }

    /// <summary>
    /// --webtest port saniye klasör: kullanıcının ayarlarına dokunmadan, fotoğraftaki görünümle (siyah zemin, sarı yazı,
    /// turkuaz konuşan adı) bir sunucu açar, GTA VI hazır yamasından örnek altyazı yayınlar ve aynı içeriği bilgisayardaki
    /// pencerenin çizimiyle kaydeder (pc-pencere.png). Telefon sayfası tarayıcıda açılıp karşılaştırılır.
    /// </summary>
    /// <summary>
    /// --storytest resim.png çıktı.txt: görüntüyü okur, yazı gruplarını çıkarır ve tam ekran süzgecinin hangilerini
    /// çevireceğini (+) hangilerini bırakacağını (-) yazar.
    /// </summary>
    public static int StoryFilterTest(string[] args)
    {
        int i = Array.IndexOf(args, "--storytest");
        var image = args[i + 1];
        var output = i + 2 < args.Length ? args[i + 2] : "story.txt";
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int code = 0;
        app.Startup += async (_, _) =>
        {
            try
            {
                var bmp = new BitmapImage(new Uri(Path.GetFullPath(image)));
                var src = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
                var pixels = new byte[src.PixelWidth * src.PixelHeight * 4];
                src.CopyPixels(pixels, src.PixelWidth * 4, 0);
                var frame = new Capture.Frame(src.PixelWidth, src.PixelHeight, pixels);
                var ocr = Ocr.WindowsOcr.Create("") ?? throw new InvalidOperationException("OCR yok");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var reading = await ocr.ReadAsync(frame, CancellationToken.None);
                var ocrMs = sw.ElapsedMilliseconds;
                var groups = Core.Text.ScreenGrouper.Group(reading, int.MaxValue);
                var kept = Core.Text.StoryFilter.Apply(groups);
                File.WriteAllLines(output, new[] { $"okuma {ocrMs} ms, {groups.Count} grup, {kept.Count} çevrilecek" }
                    .Concat(groups.Select(g => $"{(kept.Contains(g) ? "+" : "-")} {string.Join(" / ", g.Paragraphs)}")));
            }
            catch (Exception e) { File.WriteAllText(output, "HATA: " + e); code = 1; }
            app.Shutdown(code);
        };
        app.Run();
        return code;
    }

    /// <summary>
    /// --covertest resim.png çıktı.png "Türkçe metin": görüntüdeki en alt yazı grubunu altyazı sayar ve çeviri kutusunu
    /// canlı altyazıdaki gibi onun üstüne yapıştırıp resmin üstüne çizer.
    /// </summary>
    public static int CoverTest(string[] args)
    {
        int i = Array.IndexOf(args, "--covertest");
        var image = args[i + 1];
        var output = args[i + 2];
        var text = i + 3 < args.Length ? args[i + 3] : "MIRA: Köprü geçen kış çöktü. Karşıya geçmek istiyorsak sığ dönemeçten nehrin içinden yürümemiz gerekecek.";
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int code = 0;
        app.Startup += async (_, _) =>
        {
            try
            {
                var bmp = new BitmapImage(new Uri(Path.GetFullPath(image)));
                var src = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
                var pixels = new byte[src.PixelWidth * src.PixelHeight * 4];
                src.CopyPixels(pixels, src.PixelWidth * 4, 0);
                var frame = new Capture.Frame(src.PixelWidth, src.PixelHeight, pixels);
                var ocr = Ocr.WindowsOcr.Create("") ?? throw new InvalidOperationException("OCR yok");
                var reading = await ocr.ReadAsync(frame, CancellationToken.None);
                var g = Core.Text.ScreenGrouper.Group(reading, int.MaxValue).OrderByDescending(x => string.Join(" ", x.Paragraphs).Length).First();
                var s = new Core.Settings.AppSettings { Placement = Core.Settings.SubtitlePlacement.CoverRegion };
                // Kullanıcının saydam "Klasik sarı" stili: zemin yine de %100 dolu, yazı sarı.
                s.Subtitle.ApplyLook(Core.Settings.SubtitleStyle.Presets.First(p => p.Name == "Klasik sarı").Style);
                s.Subtitle.FadeMs = 0;
                var panel = Core.Text.PanelFinder.Find(pixels, frame.Width, frame.Height, g.Box, new Core.Text.TextBox(0, 0, 1, 1));
                var bg = Color.FromRgb((byte)(panel.Background >> 16), (byte)(panel.Background >> 8), (byte)panel.Background);
                var o = new Overlay.OverlayWindow(() => s) { ShowActivated = false };
                o.Show();
                o.SetTarget(new Native.RECT(-30000, 0, -30000 + frame.Width, frame.Height));
                await Task.Delay(400);
                var root = (FrameworkElement)o.Content;
                void Snap(string path)
                {
                    var dv = new DrawingVisual();
                    using (var dc = dv.RenderOpen()) dc.DrawImage(bmp, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                    var rtb = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                    rtb.Render(dv);
                    rtb.Render(root);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(rtb));
                    using var fs = File.Create(path);
                    enc.Save(fs);
                }
                o.ShowCover(panel.Panel, bg);
                await Task.Delay(300);
                Snap(Path.ChangeExtension(output, null) + "-bekliyor.png");
                o.FillCover(text, string.Join(" ", g.Paragraphs), g.Box, g.LineHeight);
                await Task.Delay(400);
                Snap(output);
                File.WriteAllText(output + ".txt", $"bulundu={panel.Found} panel={panel.Panel} yazi={g.Box} zemin=#{panel.Background:X8}");
                o.Close();
            }
            catch (Exception e) { File.WriteAllText(output + ".hata.txt", e.ToString()); code = 1; }
            app.Shutdown(code);
        };
        app.Run();
        return code;
    }

    public static int WebPageTest(string[] args)
    {
        int i = Array.IndexOf(args, "--webtest");
        int port = i + 1 < args.Length && int.TryParse(args[i + 1], out var pp) ? pp : 8799;
        int secs = i + 2 < args.Length && int.TryParse(args[i + 2], out var ss) ? ss : 120;
        var dir = i + 3 < args.Length ? args[i + 3] : ".";
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                var s = new Core.Settings.AppSettings();
                s.Subtitle = new Core.Settings.SubtitleStyle { TextColor = "#FFE14D", BackgroundColor = "#000000", Weight = Core.Settings.SubtitleWeight.Bold, Shadow = true, ColorSpeaker = true, SpeakerColor = "#2FD3A8", Outline = 0 };
                s.SubtitleWindow = new Core.Settings.SubtitleWindowSettings { Enabled = true, FontSize = 56, BackgroundOpacity = 100 };
                var hub = new Core.Server.SubtitleHub();
                var server = new Core.Server.SubtitleServer(hub, () => s) { IconProvider = Overlay.GameIcons.PngFor };
                server.Start(port);
                var pack = Core.Translation.PackCatalog.Scan(AppController.PackFolders).FirstOrDefault(p => p.Id.Contains("gta", StringComparison.OrdinalIgnoreCase) && p.GameTitle.Contains("VI"));
                const string tr = "Jason: Sesinin o kadar ince çıkabildiğini bilmiyordum valla...";
                const string en = "Jason: I didn't know his voice could go that high, actually...";
                hub.Publish("altyazi", new[] { new Core.Server.SharedItem(en, tr, null, 0.035, pack?.GameTitle, pack?.Id) });
                var board = new Overlay.SubtitleBoard { Width = 1100, Height = 240 };
                board.ApplyStyle(s);
                board.SetText("", tr, "", pack is null ? null : new Overlay.PackTag(pack.Id, pack.GameTitle));
                board.Measure(new Size(1100, 240));
                board.Arrange(new Rect(0, 0, 1100, 240));
                board.UpdateLayout();
                board.Fit();
                board.UpdateLayout();
                var rtb = new RenderTargetBitmap(1100, 240, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(board);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using (var fs = File.Create(Path.Combine(dir, "pc-pencere.png"))) enc.Save(fs);
                File.WriteAllText(Path.Combine(dir, "webtest.txt"), $"port {port} acik: {server.IsRunning} {server.LastError} yama: {pack?.Id}");
                await Task.Delay(TimeSpan.FromSeconds(secs));
                server.Stop();
            }
            catch (Exception e) { File.WriteAllText(Path.Combine(dir, "webtest.hata.txt"), e.ToString()); }
            app.Shutdown();
        };
        return app.Run();
    }

    /// <summary>--packbadgetest dosya.png: her hazır yamanın "Hazır yama" etiketli, ikonlu altyazı kutusunu ve ayrı pencereyi çizer.</summary>
    public static int PackBadgeTest(string[] args)
    {
        int i = Array.IndexOf(args, "--packbadgetest");
        var path = i + 1 < args.Length ? args[i + 1] : "yama-rozet.png";
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += (_, _) =>
        {
            try
            {
                var packs = Core.Translation.PackCatalog.Scan(AppController.PackFolders).Where(p => !p.Id.StartsWith("pool-")).ToList();
                var panel = new StackPanel { Width = 1280, Background = new LinearGradientBrush(Color.FromRgb(0x4A, 0x5A, 0x6A), Color.FromRgb(0x16, 0x20, 0x29), 90) };
                var style = new Core.Settings.SubtitleStyle();
                foreach (var p in packs)
                {
                    var tag = new Overlay.PackTag(p.Id, p.GameTitle);
                    var b = Overlay.SubtitleVisual.Build(style, "Acele et, şerif adamları her an burada olabilir!", null, 30, 1000, tag);
                    b.HorizontalAlignment = HorizontalAlignment.Center;
                    b.Margin = new Thickness(0, 34, 0, 6);
                    panel.Children.Add(new TextBlock { Text = $"{p.GameTitle}  →  {Overlay.GameIcons.Monogram(p.Id, p.GameTitle)}", Foreground = Brushes.White, Margin = new Thickness(20, 10, 0, 0), FontSize = 13 });
                    panel.Children.Add(b);
                }
                var s = new Core.Settings.AppSettings();
                var board = new Overlay.SubtitleBoard { Width = 900, Height = 200, Margin = new Thickness(0, 30, 0, 20) };
                board.ApplyStyle(s);
                if (packs.Count > 0) board.SetText("", "Acele et, şerif adamları her an burada olabilir!", "Hurry up, the sheriff's men could be here any minute!", new Overlay.PackTag(packs[0].Id, packs[0].GameTitle));
                panel.Children.Add(new TextBlock { Text = "Ayrı altyazı penceresi", Foreground = Brushes.White, Margin = new Thickness(20, 20, 0, 0), FontSize = 13 });
                panel.Children.Add(board);
                panel.Measure(new Size(1280, double.PositiveInfinity));
                panel.Arrange(new Rect(panel.DesiredSize));
                panel.UpdateLayout();
                board.Fit();
                panel.UpdateLayout();
                var rtb = new RenderTargetBitmap(1280, (int)Math.Ceiling(panel.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
                rtb.Render(panel);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using var fs = File.Create(path);
                enc.Save(fs);
            }
            catch (Exception e) { File.WriteAllText(path + ".hata.txt", e.ToString()); }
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

    private static double Scale = 1;

    /// <summary>Üstteki yarı saydam pencereyi (ör. "Nasıl çalışır?") alttaki ana pencerenin üstüne koyup tek görüntü yapar.</summary>
    private static void SaveOverlay(Window under, Window over, string path)
    {
        var root = (FrameworkElement)under.Content;
        int width = (int)Math.Ceiling(root.ActualWidth), height = (int)Math.Ceiling(root.ActualHeight);
        var dpi = VisualTreeHelper.GetDpi(root);
        double kx = dpi.DpiScaleX * Scale, ky = dpi.DpiScaleY * Scale;
        var rtb = new RenderTargetBitmap((int)(width * kx), (int)(height * ky), 96 * kx, 96 * ky, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), null, new Rect(0, 0, width, height));
            dc.DrawRectangle(Brush(root, width, height), null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(over) { Stretch = Stretch.Fill }, null, new Rect(0, 0, width, height));
        }
        rtb.Render(visual);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var f = File.Create(path);
        enc.Save(f);
    }

    private static void Save(Window w, string path)
    {
        var root = (FrameworkElement)w.Content;
        int width = (int)Math.Ceiling(root.ActualWidth), height = (int)Math.Ceiling(root.ActualHeight);
        var dpi = VisualTreeHelper.GetDpi(root);
        double kx = dpi.DpiScaleX * Scale, ky = dpi.DpiScaleY * Scale;
        var rtb = new RenderTargetBitmap((int)(width * kx), (int)(height * ky), 96 * kx, 96 * ky, PixelFormats.Pbgra32);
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

internal sealed class TestVelopackLogger : Velopack.Logging.IVelopackLogger
{
    public void Log(Velopack.Logging.VelopackLogLevel level, string? message, Exception? exception) { }
}
