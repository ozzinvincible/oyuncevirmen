using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using OyunCevirmen.App.Services;
using OyunCevirmen.App.UI;
using Velopack;
using Forms = System.Windows.Forms;

namespace OyunCevirmen.App;

public static class Program
{
    /// <summary>"Pencereni göster" sinyali; temiz kullanıcı denemesinde (OYUNCEVIRMEN_VERI) kurulu uygulamanınkinden ayrı.</summary>
    internal static string ShowSignalName =>
        Environment.GetEnvironmentVariable("OYUNCEVIRMEN_VERI") is { Length: > 0 } ? "OyunCevirmen.Goster.Deneme" : "OyunCevirmen.Goster";

    [STAThread]
    public static int Main(string[] args)
    {
        // Velopack: kurulum/güncelleme/kaldırma kancaları en başta çalışmalı.
        VelopackApp.Build().Run();

#if DEBUG
        if (args.Contains("--uishot"))
            return UiShots.Run(args);
        if (args.Contains("--rptest"))
            return UiShots.RemotePlayTest(args);
        if (args.Contains("--updatecardtest"))
            return UiShots.UpdateCardTest(args);
        if (args.Contains("--packsynctest"))
            return UiShots.PackSyncTest(args);
        if (args.Contains("--covertest"))
            return UiShots.CoverTest(args);
        if (args.Contains("--storytest"))
            return UiShots.StoryFilterTest(args);
        if (args.Contains("--webtest"))
            return UiShots.WebPageTest(args);
        if (args.Contains("--packbadgetest"))
            return UiShots.PackBadgeTest(args);
        if (args.Contains("--updatetest"))
            return UiShots.UpdateSourceTest(args);
        if (args.Contains("--centertest"))
            return UiShots.CenterTest(args);
        if (args.Contains("--subwintest"))
            return UiShots.SubtitleWindowTest(args);
        if (args.Contains("--livetest"))
            return LiveTest.Run(args);
        if (args.Contains("--overlaytest"))
            return LiveTest.OverlayTest(args);
        if (args.Contains("--regiontest"))
            return LiveTest.RegionTest(args);
        if (args.Contains("--wgctest"))
            return WgcTest.Run(args);
        if (args.Contains("--fakegame"))
            return LiveTest.FakeGame();
        if (args.Contains("--iconexport"))
        {
            var app0 = new Application();
            UI.Brand.Export(args.SkipWhile(a => a != "--iconexport").Skip(1).FirstOrDefault() ?? "simge");
            return 0;
        }
        if (args.Contains("--splashtest"))
            return UI.SplashWindow.Test(args);
#endif
        if (args.Contains("--authtest"))
            return AuthSelfTest.Run(args);

        if (args.Contains("--selftest"))
            return SelfTest.Run(args);

        if (args.Contains("--phonetest"))
            return PhoneTest.Run(args);
        if (args.Contains("--ps5test"))
            return Ps5NativeTest.Run(args.SkipWhile(a => a != "--ps5test").Skip(1).FirstOrDefault() ?? ".");

        // ShowSignalName de aynı ayrımı yapar.
        // Ayrı veri klasörüyle (temiz kullanıcı denemesi) açılan kopya, kurulu uygulamayla çakışmasın.
        var instance = Environment.GetEnvironmentVariable("OYUNCEVIRMEN_VERI") is { Length: > 0 } ? "OyunCevirmen.TekKopya.Deneme" : "OyunCevirmen.TekKopya";
        using var mutex = new Mutex(true, instance, out bool first);
        if (!first)
        {
            // Zaten açık: açık olana "pencereni göster" de.
            try { using var e = EventWaitHandle.OpenExisting(ShowSignalName); e.Set(); } catch { }
            return 0;
        }

        var app = new App();
        return app.Run();
    }
}

public sealed class App : Application
{
    private AppController? _controller;
    private MainWindow? _main;
    private Forms.NotifyIcon? _tray;
    private EventWaitHandle? _showSignal;

    public App()
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += (_, e) =>
        {
            Log.Error("Beklenmeyen hata", e.Exception);
            MessageBox.Show("Beklenmeyen bir hata oluştu:\n\n" + e.Exception.Message + "\n\nAyrıntılar günlük dosyasında: " + Log.PathName,
                "Oyun Çevirmen", MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Görev hatası", e.Exception);
            e.SetObserved();
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _controller = new AppController(Dispatcher);
        _controller.Initialize();
        // Renk teması: Theme* fırçaları ve sonradan açılan her pencerede Fluent vurgu renkleri.
        UI.ThemeManager.Apply(Core.Settings.Themes.Resolve(_controller.Settings.Theme));
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) => { if (sender is Window w) UI.ThemeManager.ApplyWindow(w); }));
        _controller.Access = new AccessManager(_controller, Dispatcher);
        _controller.Games = new GameDetector(_controller, Dispatcher);
        _controller.Games.Start();

        UI.ScreenCenter.Register();
        _main = new MainWindow(_controller);
        CreateTray();

        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowSignalName);
        var t = new Thread(() =>
        {
            while (_showSignal.WaitOne())
                Dispatcher.InvokeAsync(() => ShowMain());
        }) { IsBackground = true };
        t.Start();

        bool updated = e.Args.Contains(Updater.UpdatedArg);
        if (updated)
        {
            Log.Info($"Oyun Çevirmen {_controller.Updater.CurrentVersion} sürümüne güncellendi.");
            _controller.Status($"Oyun Çevirmen {_controller.Updater.CurrentVersion} sürümüne güncellendi.", overlaySeconds: 5);
        }
        bool background = e.Args.Contains(Updater.BackgroundArg);
        if (!background && (!_controller.Settings.StartMinimized || !_controller.Settings.FirstRunDone))
        {
            // Güncellemeden sonra kendiliğinden yeniden açılışta açılış animasyonu oynatılmaz.
            if (_controller.Settings.SplashEnabled && !e.Args.Contains("--sessiz") && !updated)
            {
                // Açılış animasyonu, bitince (ya da tıklanınca) ana pencere.
                var splash = new SplashWindow(_controller.Settings.SplashSound);
                splash.Finished += () => ShowMain();
                try { splash.Show(); }
                catch (Exception ex) { Log.Error("Açılış animasyonu", ex); ShowMain(); }
            }
            else ShowMain();
        }
        else if (updated) _tray!.ShowBalloonTip(3000, "Oyun Çevirmen", $"{_controller.Updater.CurrentVersion} sürümüne güncellendi. Arka planda çalışıyor.", Forms.ToolTipIcon.Info);
        else _tray!.ShowBalloonTip(3000, "Oyun Çevirmen", $"Arka planda çalışıyor. {_controller.Settings.HotkeyScreen}: ekranı çevir.", Forms.ToolTipIcon.Info);
        _ = NoticePsnReloginAsync();
        _controller.PoolInvite += game => Dispatcher.BeginInvoke(() => OnPoolInvite(game));
        _controller.ForcedUpdate += () => Dispatcher.BeginInvoke(ShowForcedUpdate);
        // Giriş ya da çıkış yapılınca çevrimiçi sayaca hemen bildirilir (yönetim panelinde e-posta 4 dakika beklemez).
        _controller.Access!.Changed += () => _controller.Counter.Poke();
    }

    private ForcedUpdateDialog? _forced;

    /// <summary>3 ya da daha çok sürüm geride: ekranın ortasında kapatılamayan güncelleme penceresi.</summary>
    private void ShowForcedUpdate()
    {
        if (_forced is not null)
        {
            _forced.Activate();
            return;
        }
        var u = _controller!.Updater;
        _forced = new ForcedUpdateDialog(_controller, u.CurrentVersion, u.AnnouncedVersion ?? "", u.ReleasesBehind, Quit);
        _forced.Closed += (_, _) => _forced = null;
        _forced.Show();
        _forced.Activate();
    }

    private Core.Settings.GameIdentity? _poolInviteGame;
    private bool _poolInvitePending;

    /// <summary>
    /// Hazır yaması olmayan oyun algılandı. Ana pencere açıksa katkı penceresi hemen üstünde açılır; değilse (oyun
    /// tam ekranda) oyunun önüne atlamaz: Windows bildirimi gelir, pencere uygulama açılınca gösterilir.
    /// </summary>
    private void OnPoolInvite(Core.Settings.GameIdentity? game)
    {
        _poolInviteGame = game;
        _poolInvitePending = true;
        if (_main is { IsVisible: true } m && m.WindowState != WindowState.Minimized) ShowPoolInvite();
        else _tray?.ShowBalloonTip(8000, game is null ? "Bu oyunun hazır yaması yok" : $"{game.Title}: hazır yama yok",
            "Bu oyunu hazır yama listesine eklemeye destek olmak ister misin? Tıklayın.", Forms.ToolTipIcon.Info);
    }

    private void ShowPoolInvite()
    {
        if (!_poolInvitePending || _main is not { IsVisible: true } main) return;
        _poolInvitePending = false;
        var game = _poolInviteGame;
        var dlg = new PoolInviteDialog(main, game?.Title ?? "");
        dlg.ShowDialog();
        _controller!.AnswerPoolInvite(game, dlg.ConfirmedTitle);
    }

    private bool _psnNoticePending;

    /// <summary>
    /// PS5 hesabını bu özellikten önce bağlamış kullanıcılara bir kez: otomatik oyun tanıma için yeniden giriş.
    /// Eski izinle alınmış (çevrimiçi durumu okuyamayan) anahtar da silinir.
    /// </summary>
    private async Task NoticePsnReloginAsync()
    {
        var rp = _controller.Settings.RemotePlay;
        if (rp.PresenceTokenProtected.Length > 0 && rp.PresenceClientVersion < Core.RemotePlay.PsnAuth.ClientVersion)
        {
            rp.PresenceTokenProtected = "";
            _controller.SaveSettings();
        }
        if (rp.PresenceReloginPopupShown || !_controller.Presence.NeedsRelogin(_controller.RemotePlay.HasAccount)) return;
        await Task.Delay(TimeSpan.FromSeconds(6));
        _psnNoticePending = true;
        _controller.Status("Yeni: PS5'te açık oyun otomatik tanınıyor. Açmak için PS5 ve Telefon sekmesinde bir kez yeniden Sony girişi yapın.", overlaySeconds: 0);
        // Ana pencere açıksa uyarı hemen uygulamanın içinde; değilse Windows bildirimi, pencere açılınca da içeride.
        if (_main is { IsVisible: true }) ShowPsnNotice();
        else _tray?.ShowBalloonTip(8000, "Otomatik oyun tanıma", "PS5'te açık oyunu tanımak için bir kez yeniden Sony girişi gerekiyor. Tıklayın.", Forms.ToolTipIcon.Info);
    }

    /// <summary>Bekleyen yeniden giriş uyarısını ana pencerenin üstünde gösterir (bir kez).</summary>
    private void ShowPsnNotice()
    {
        if (!_psnNoticePending || _main is not { IsVisible: true } main) return;
        _psnNoticePending = false;
        _controller!.Settings.RemotePlay.PresenceReloginNoticeShown = true;
        _controller.Settings.RemotePlay.PresenceReloginPopupShown = true;
        _controller.SaveSettings();
        var dlg = new PsnReloginDialog(main);
        dlg.ShowDialog();
        if (dlg.LoginNow) main.StartPsnRelogin();
    }

    public void ShowMain(string? tab = null)
    {
        if (_main is null) return;
        // Hesap zorunlu: oturum yoksa önce giriş; giriş yapılmazsa uygulama kapanır.
        if (_controller?.Access is { Enabled: true, SignedIn: false } access)
        {
            if (access.LoginOpen) return;
            if (!access.EnsureSignedIn()) { Quit(); return; }
        }
        if (tab is not null) _main.SelectTab(tab);
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
        if (_psnNoticePending) _main.Dispatcher.BeginInvoke(ShowPsnNotice, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        else if (_poolInvitePending) _main.Dispatcher.BeginInvoke(ShowPoolInvite, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private void CreateTray()
    {
        var c = _controller!;
        System.Drawing.Icon icon;
        var res = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
        icon = res is null ? System.Drawing.SystemIcons.Application : new System.Drawing.Icon(res.Stream);

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add($"Ekranı çevir ({c.Settings.HotkeyScreen})", null, (_, _) => _ = c.ToggleScreenAsync());
        menu.Items.Add($"Canlı bölge çevirisi ({c.Settings.HotkeyLive})", null, (_, _) => c.ToggleLive());
        menu.Items.Add($"Canlı tam ekran ({c.Settings.HotkeyLiveScreen})", null, (_, _) => c.ToggleLiveScreen());
        menu.Items.Add($"Bölge seç ({c.Settings.HotkeySelectRegion})", null, (_, _) => _ = c.SelectRegionAsync());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Ayarlar", null, (_, _) => ShowMain());
        menu.Items.Add("Kurulum Rehberi", null, (_, _) => ShowMain("rehber"));
        if (c.Access is { Enabled: true } access)
            menu.Items.Add("Hesap", null, (_, _) => { if (access.SignedIn) ShowMain("ana"); else access.RequestLogin(); });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Çıkış", null, (_, _) => Quit());

        _tray = new Forms.NotifyIcon
        {
            Icon = icon,
            Text = "Oyun Çevirmen",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _tray.DoubleClick += (_, _) => ShowMain();
        _tray.BalloonTipClicked += (_, _) =>
        {
            if (_psnNoticePending || _poolInvitePending) ShowMain();
        };
    }

    public void Quit()
    {
        try
        {
            _controller?.Access?.Save();
            _controller?.Updater.ApplyOnExit();
            if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); }
            _main?.AllowClose();
            _main?.Close();
            _controller?.Dispose();
        }
        catch (Exception e) { Log.Error("Çıkış", e); }
        Shutdown();
    }
}
