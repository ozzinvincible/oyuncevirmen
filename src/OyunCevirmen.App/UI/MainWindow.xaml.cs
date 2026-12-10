using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using OyunCevirmen.App.Capture;
using OyunCevirmen.App.Native;
using OyunCevirmen.App.Ocr;
using OyunCevirmen.App.Overlay;
using OyunCevirmen.App.Services;
using OyunCevirmen.Core.Server;
using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Translation;
using QRCoder;
using TextBox = OyunCevirmen.Core.Text.TextBox;

namespace OyunCevirmen.App.UI;

public partial class MainWindow : Window
{
    private readonly AppController _c;
    private readonly DispatcherTimer _saveTimer;
    private bool _loading = true;
    private bool _allowClose;

    public MainWindow(AppController controller)
    {
        _c = controller;
        InitializeComponent();
        DataContext = _c.Settings;

        // Pencere her görünür olduğunda (tepsiden, alan seçiminden dönünce) ve görev çubuğundan geri açılınca ekranın ortasında.
        IsVisibleChanged += (_, e) => { if (e.NewValue is true && IsLoaded) ScreenCenter.CenterWhenShown(this); };
        // Pencere öne gelince hemen yeni sürüm yoklaması (en çok yarım dakikada bir).
        Activated += (_, _) => _c.WakeUpdateCheck();
        var lastState = WindowState;
        StateChanged += (_, _) =>
        {
            if (lastState == WindowState.Minimized && WindowState == WindowState.Normal) ScreenCenter.CenterWhenShown(this);
            lastState = WindowState;
        };

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            _c.SaveSettings();
            RefreshSummary();
        };
        // Herhangi bir alan değişince ayarları (kısa gecikmeyle) kaydet.
        AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new RoutedEventHandler(AnyChanged));
        AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler(AnyChanged));
        AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler(AnyChanged));
        AddHandler(Selector.SelectionChangedEvent, new RoutedEventHandler(AnyChanged));
        AddHandler(RangeBase.ValueChangedEvent, new RoutedEventHandler(AnyChanged));

        _c.StateChanged += () => Dispatcher.InvokeAsync(RefreshState);
        // Altyazı oyundan kısayolla büyütüldü/taşındı: kaydırıcılar ve önizleme yeni değeri göstersin.
        _c.SubtitleAdjusted += () => Dispatcher.InvokeAsync(() => { RebindSubtitle(); RefreshSubtitlePreview(); });
        _c.StatusChanged += msg => Dispatcher.InvokeAsync(() => AddLog(msg));
        _c.TranslationChanged += () => Dispatcher.InvokeAsync(() =>
        {
            LastTr.Text = string.IsNullOrEmpty(_c.LastTranslation) ? "Henüz çeviri yok." : _c.LastTranslation;
            LastEn.Text = _c.LastSource;
            RefreshHomeBubble();
            PrevTr.Text = _c.LastTranslation;
            PrevEn.Text = _c.LastSource;
        });

        if (_c.Access is { } access) access.Changed += () => Dispatcher.InvokeAsync(RefreshAccount);
        // Oyun algılanınca profil açılmış ya da yenisi oluşturulmuş olabilir: listeler ve özet yenilensin.
        _c.PacksChanged += () => Dispatcher.InvokeAsync(() => { ShowPackFor(SelectedProfile); RefreshSummary(); RefreshHome(); });
        UI.PackStatusConverter.Store = _c.Store;
        _c.Presence.StatusChanged += () => Dispatcher.InvokeAsync(RefreshPsnPresence);
        _c.PackSyncChanged += () => Dispatcher.InvokeAsync(() =>
        {
            RefreshPackSync();
            // İndirme bitince listedeki "güncel / güncelleme var" yazıları yenilensin.
            if (_c.PackSyncProgress is null && !_c.Store.Busy) RefreshPackList();
        });
        _c.Store.LoadLocal();
        RefreshPackSync();
        if (_c.Games is { } games) games.Changed += () => Dispatcher.InvokeAsync(() =>
        {
            RefreshProfileLists();
            ProfileList.SelectedItem = _c.Settings.ActiveProfile;
            RefreshSummary();
            RefreshState();
        });

        Loaded += (_, _) =>
        {
            // Menü vurgusunu ilk sayfaya animasyonsuz yerleştir (düzen tamamlanınca).
            Dispatcher.InvokeAsync(() => MoveNavIndicator(animate: false), DispatcherPriority.Loaded);
            LoadControls();
            RefreshAccount();
            _loading = false;
            if (!_c.Settings.FirstRunDone)
            {
                _c.Settings.FirstRunDone = true;
                _c.SaveSettings();
                SelectTab("rehber");
            }
            if (!_c.Settings.SetupWizardDone)
                Dispatcher.InvokeAsync(ShowSetupWizard, DispatcherPriority.ApplicationIdle);
            _ = RunChecksAsync();
            SetupPreview();
            SetupSubtitleWindowUi();
            SetupRemotePlayUi();
            SetupHome();
            SetupTheme();
            _c.Counter.Changed += () => Dispatcher.InvokeAsync(RefreshOnline);
            RefreshOnline();
        };
    }

    /// <summary>Kurulum sihirbazını açar; kapanınca ayarlara bağlı denetimleri yeniler.</summary>
    public void ShowSetupWizard()
    {
        try
        {
            new SetupWizard(_c) { Owner = this }.ShowDialog();
        }
        catch (Exception ex) { Log.Error("Kurulum sihirbazı", ex); }
        bool was = _loading;
        _loading = true;
        try
        {
            DataContext = null;
            DataContext = _c.Settings;
        }
        finally { _loading = was; }
        RefreshSummary();
        RefreshLocalInfo();
    }

    private void OpenWizard_Click(object sender, RoutedEventArgs e) => ShowSetupWizard();

    // ===================== Genel =====================

    public void SelectTab(string tag)
    {
        foreach (TabItem t in Tabs.Items)
            if ((string)t.Tag == tag) { Tabs.SelectedItem = t; break; }
        if (tag == "rehber") _ = RunChecksAsync();
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Sayfaların içindeki açılır listelerin seçim olayları da buraya kabarır; yalnız menü değişimi.
        if (!ReferenceEquals(e.OriginalSource, Tabs) || !IsLoaded) return;
        MoveNavIndicator(animate: true);
        BuildSubNav();
        // Menüde aşağı inildiyse sayfa alttan, yukarı çıkıldıysa üstten gelir.
        int dir = 1;
        if (e.RemovedItems.Count > 0 && e.AddedItems.Count > 0)
            dir = Tabs.Items.IndexOf(e.AddedItems[0]) >= Tabs.Items.IndexOf(e.RemovedItems[0]) ? 1 : -1;
        if (Tabs.Template.FindName("PART_SelectedContentPresenter", Tabs) is FrameworkElement page) Motion.PageIn(page, dir);
        UpdatePreviewActive();
        if (Tabs.SelectedItem is TabItem { Tag: "gorunum" }) RefreshScreenMap();
    }

    private void MoveNavIndicator(bool animate)
    {
        if (Tabs.Template.FindName("Indicator", Tabs) is FrameworkElement indicator
            && Tabs.Template.FindName("NavHost", Tabs) is FrameworkElement host)
            Motion.MoveIndicator(indicator, host, NavLeader(Tabs.SelectedItem as TabItem), animate);
    }

    /// <summary>Sol menüde seçili görünen madde: gruptaki gizli sayfalar için grubun ilk (görünen) sayfası.</summary>
    private TabItem? NavLeader(TabItem? tab)
    {
        if (tab is null || Nav.GetGroup(tab) is not { } g) return tab;
        return Tabs.Items.OfType<TabItem>().FirstOrDefault(t => Nav.GetGroup(t) == g && t.Visibility == Visibility.Visible) ?? tab;
    }

    /// <summary>Ayarlar / Yardım gibi gruplarda içeriğin üstündeki yatay alt menü.</summary>
    private void BuildSubNav()
    {
        if (Tabs.Template.FindName("SubNavBar", Tabs) is not Border bar || Tabs.Template.FindName("SubNav", Tabs) is not StackPanel host) return;
        host.Children.Clear();
        var sel = Tabs.SelectedItem as TabItem;
        var group = sel is null ? null : Nav.GetGroup(sel);
        if (group is null) { bar.Visibility = Visibility.Collapsed; return; }
        bar.Visibility = Visibility.Visible;
        foreach (var t in Tabs.Items.OfType<TabItem>().Where(t => Nav.GetGroup(t) == group))
        {
            bool on = ReferenceEquals(t, sel);
            var b = new Button
            {
                Content = Nav.GetLabel(t) ?? t.Header as string ?? "",
                Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(14, 7, 14, 7),
                FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal,
                Opacity = on ? 1 : 0.7,
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            if (on) b.SetResourceReference(Control.BorderBrushProperty, "ThemeAccent");
            var target = t;
            b.Click += (_, _) => Tabs.SelectedItem = target;
            host.Children.Add(b);
        }
    }

    public void AllowClose() => _allowClose = true;

    protected override void OnClosing(CancelEventArgs e)
    {
        // Sağ üstteki çarpı uygulamayı tamamen kapatır (tepsideki "Çıkış" ile aynı: ayarlar kaydedilir, PS5 bağlantısı kapanır).
        if (!_allowClose && !Dispatcher.HasShutdownStarted)
        {
            e.Cancel = true;
            if (_saveTimer.IsEnabled) { _saveTimer.Stop(); _c.SaveSettings(); }
            if (System.Windows.Application.Current is App app) Dispatcher.BeginInvoke(app.Quit);
            else Hide();
            return;
        }
        base.OnClosing(e);
    }

    private void AnyChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _saveTimer.Stop();
        _saveTimer.Start();
        // Görünüm ayarı değiştiyse önizleme ve ekrandaki altyazı hemen yenilensin (bağlama değeri yazdıktan sonra).
        Dispatcher.InvokeAsync(() =>
        {
            RefreshSubtitlePreview();
            _c.PreviewSubtitleLook(sampleIfEmpty: false);
        }, DispatcherPriority.Background);
    }

    // ===================== Altyazı görünümü =====================

    private const string PreviewText = "KARAKTER: Acele et, şerif adamları her an burada olabilir!";
    private const string PreviewSource = "KARAKTER: Hurry up, the sheriff's men could be here any minute!";

    private void LoadSubtitleControls()
    {
        var s = _c.Settings;
        SizeKeysHint.Text = $"   canlı altyazıda {s.HotkeySubtitleBigger} / {s.HotkeySubtitleSmaller}";
        var fonts = Fonts.SystemFontFamilies.Select(f => f.Source).Distinct().OrderBy(n => n, StringComparer.CurrentCulture).ToList();
        foreach (var box in new[] { SubtitleFontBox, BoxFontBox })
        {
            var text = box.Text;
            box.Items.Clear();
            foreach (var name in fonts)
                box.Items.Add(new ComboBoxItem { Content = name, FontFamily = new FontFamily(name), FontSize = 14 });
            box.Text = text;
        }

        PresetPanel.Children.Clear();
        foreach (var (name, style) in SubtitleStyle.Presets)
        {
            var sample = SubtitleVisual.Build(style, "Altyazı örneği", null, 17, 170);
            sample.HorizontalAlignment = HorizontalAlignment.Center;
            sample.VerticalAlignment = VerticalAlignment.Center;
            var scene = new Border
            {
                Width = 184, Height = 70, CornerRadius = new CornerRadius(10), ClipToBounds = true,
                Background = new LinearGradientBrush(Color.FromRgb(0xC9, 0xB8, 0x8F), Color.FromRgb(0x1E, 0x2A, 0x33), 0),
                Child = sample,
            };
            var content = new StackPanel();
            content.Children.Add(scene);
            content.Children.Add(new TextBlock { Text = name, Margin = new Thickness(2, 6, 0, 0), FontWeight = FontWeights.SemiBold });
            var button = new Button { Content = content, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(8), ToolTip = "Renkleri ve yazıyı bu stile çevir (boyut ve yer değişmez)" };
            var preset = style;
            button.Click += (_, _) => ApplySubtitlePreset(preset);
            PresetPanel.Children.Add(button);
        }
        RefreshSubtitlePreview();
    }

    private void ApplySubtitlePreset(SubtitleStyle preset)
    {
        _c.Settings.Subtitle.ApplyLook(preset);
        // Ayrı altyazı penceresi de aynı görünüme geçsin: yazı boyutu ve arka plan koyuluğu.
        SubtitleStyle.ApplyWindowLook(preset, _c.Settings.SubtitleWindow);
        _c.SubtitleWin?.ApplyStyle();
        RebindSubtitleWindow();
        AfterSubtitleCodeChange();
    }

    private void SubtitleResetLayout_Click(object sender, RoutedEventArgs e)
    {
        var st = _c.Settings.Subtitle;
        var d = new SubtitleStyle();
        st.Scale = d.Scale;
        st.OffsetPercent = d.OffsetPercent;
        st.MaxWidthPercent = d.MaxWidthPercent;
        st.Align = d.Align;
        st.LineSpacing = d.LineSpacing;
        AfterSubtitleCodeChange();
    }

    /// <summary>Ayar koddan değişti: denetimler yeni değeri göstersin, kaydet, önizlemeyi ve oyundaki altyazıyı yenile.</summary>
    private void AfterSubtitleCodeChange()
    {
        RebindSubtitle();
        _c.SaveSettings();
        RefreshSubtitlePreview();
        _c.PreviewSubtitleLook(sampleIfEmpty: false);
    }

    /// <summary>Ayar nesnesi değişiklik bildirmediği için altyazı denetimlerini yeniden bağlar.</summary>
    private void RebindSubtitle()
    {
        bool was = _loading;
        _loading = true;
        try
        {
            SubtitleSection.DataContext = null;
            SubtitleSection.DataContext = _c.Settings;
        }
        finally { _loading = was; }
    }

    /// <summary>Ayrı pencere denetimlerini (yazı boyutu, koyuluk) koddan değişen ayarlarla yeniler.</summary>
    private void RebindSubtitleWindow()
    {
        bool was = _loading;
        _loading = true;
        try
        {
            SubWinCard.DataContext = null;
            SubWinCard.DataContext = _c.Settings;
        }
        finally { _loading = was; }
    }

    private void SubPreview_SizeChanged(object sender, SizeChangedEventArgs e) => RefreshSubtitlePreview();

    private void RefreshSubtitlePreview()
    {
        if (SubPreviewArea is null || SubPreviewArea.ActualWidth <= 0) return;
        var s = _c.Settings;
        var st = s.Subtitle;
        double width = SubPreviewArea.ActualWidth;
        double fontSize = Math.Clamp(s.BarFontSize * 0.8 * st.Scale, 10, 90);
        double maxWidth = Math.Max(120, width * Math.Clamp(st.MaxWidthPercent, 20, 100) / 100.0);
        bool showSource = s.ShowSourceInBar;
        // Ayrı altyazı penceresi açıksa önizleme, o pencerenin küçültülmüş birebir kopyasıdır: aynı oran, aynı yazı
        // boyutu, aynı satır kırılması, aynı stil (konuşan adı rengi, kenarlık, gölge).
        if (s.SubtitleWindow.Enabled)
        {
            var dip = SubtitleWindow.DipSize(s.SubtitleWindow);
            var board = new SubtitleBoard { Width = dip.Width, Height = dip.Height };
            board.ApplyStyle(s);
            board.SetText("", PreviewText, s.SubtitleWindow.ShowSource ? PreviewSource : "");
            var frame = new Border
            {
                Child = new Viewbox { Stretch = Stretch.Uniform, Child = board },
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                ToolTip = $"Ayrı altyazı penceresi ({s.SubtitleWindow.Width}×{s.SubtitleWindow.Height}) küçültülmüş hâli",
            };
            SubPreviewArea.Children.Clear();
            SubPreviewArea.Children.Add(frame);
            // Viewbox ölçüyü sonradan bildiği için yazıyı yerleşimden sonra sığdır.
            board.Loaded += (_, _) => board.Fit();
            return;
        }
        var bubble = SubtitleVisual.Build(st, PreviewText, showSource ? PreviewSource : null, fontSize, maxWidth);
        bubble.VerticalAlignment = VerticalAlignment.Bottom;
        bubble.HorizontalAlignment = st.Align switch
        {
            SubtitleAlign.Left => HorizontalAlignment.Left,
            SubtitleAlign.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Center,
        };
        double side = (width - maxWidth) / 2;
        bubble.Margin = new Thickness(st.Align == SubtitleAlign.Left ? side : 0, 0, st.Align == SubtitleAlign.Right ? side : 0,
                                      Math.Max(0, st.OffsetPercent) * 1.2);
        SubPreviewArea.Children.Clear();
        SubPreviewArea.Children.Add(bubble);
    }

    private void AddLog(string msg)
    {
        StatusText.Text = msg;
        LogList.Items.Insert(0, $"{DateTime.Now:HH:mm:ss}  {msg}");
        while (LogList.Items.Count > 100) LogList.Items.RemoveAt(LogList.Items.Count - 1);
    }

    private void LoadControls()
    {
        var s = _c.Settings;
        RefreshLocalInfo();
        // Ana sayfa
        RefreshHomeKeys();

        StreamOverlayBox.SelectedIndex = (int)s.StreamOverlay;
        LoadSubtitleControls();

        // Kaynak
        SrcScreen.IsChecked = s.Source == CaptureSourceKind.Screen;
        SrcWindow.IsChecked = s.Source == CaptureSourceKind.Window;
        var monitors = ScreenCapture.Monitors();
        MonitorBox.ItemsSource = monitors.Select(m => m.Name).ToList();
        MonitorBox.SelectedIndex = Math.Clamp(s.MonitorIndex, 0, monitors.Count - 1);
        KeyerMonitor.ItemsSource = monitors.Select(m => m.Name).ToList();
        KeyerMonitor.SelectedIndex = monitors.Count > 1 ? 1 : 0;
        RefreshWindowList();
        var langs = new List<string> { "Otomatik" };
        langs.AddRange(WindowsOcr.AvailableLanguages());
        OcrLangBox.ItemsSource = langs;
        OcrLangBox.SelectedItem = string.IsNullOrEmpty(s.OcrLanguage) || !langs.Contains(s.OcrLanguage) ? "Otomatik" : s.OcrLanguage;

        // Çeviri
        if (!string.IsNullOrEmpty(s.GeminiApiKeyProtected)) GeminiKey.Password = _c.Options.GeminiApiKey;
        if (!string.IsNullOrEmpty(s.OpenAiKeyProtected)) OpenAiKey.Password = _c.Options.OpenAiKey;

        // Profiller
        ProfileList.ItemsSource = s.Profiles;
        RefreshPackList();
        ProfileList.SelectedItem = s.ActiveProfile;

        // Kısayollar
        AutoStart.IsChecked = AutoStartEnabled();

        VersionText.Text = $"Sürüm {_c.Updater.CurrentVersion}";
        RefreshRegionText();
        RefreshSummary();
        RefreshState();
        RefreshServerInfo();
        RefreshOcrInfo();
    }

    private void RefreshSummary()
    {
        var s = _c.Settings;
        var (main, fast, hybrid) = _c.Translation.PickEngines(s);
        var src = s.Source == CaptureSourceKind.Screen ? "ekran" : $"pencere ({s.WindowTitle})";
        // Kartta kısa ad ("Yerel çeviri (ekran kartı)" → "Yerel çeviri"); tam adı üstüne gelince görünür.
        var engineName = main?.DisplayName ?? "Seçilmedi";
        int paren = engineName.IndexOf(" (", StringComparison.Ordinal);
        CardEngineValue.Text = paren > 0 ? engineName[..paren] : engineName;
        CardEngineValue.ToolTip = engineName;
        EngineSummary.Text = _c.Packs.Count > 0 ? $"Hazır yama: {_c.Packs.Title}"
            : hybrid ? $"Hızlı ön çeviri: {fast?.DisplayName}"
            : $"OCR: {(s.Ocr == OcrEngineKind.Paddle ? "PaddleOCR" : "Windows")} · kaynak: {src}";
        EngineSummary.ToolTip = $"Çeviri: {main?.DisplayName ?? "yok"}{(hybrid ? $"\nHızlı ön çeviri: {fast?.DisplayName}" : "")}\nKaynak: {src}\nOCR: {(s.Ocr == OcrEngineKind.Paddle ? "PaddleOCR" : "Windows")}"
                             + (_c.Packs.Count > 0 ? $"\nPaket: {_c.Packs.Title}" : "");
        CacheInfo.Text = $"Bu profilin önbelleğinde {_c.Cache.Count(s.ActiveProfileId):N0} çeviri var.";
        RefreshHomeKeys();
        RefreshServerInfo();
        RefreshHome();
    }

    private void RefreshState()
    {
        RefreshAutoRegion();
        RefreshPhoneButton();
        ScreenTitle.Text = _c.LiveScreenRunning || _c.ScreenShown ? "Çeviriyi durdur" : "Tek seferlik çevir";
        var parts = new List<string>();
        if (_c.ScreenShown) parts.Add("Ekran çevirisi gösteriliyor");
        if (_c.LiveRunning) parts.Add("Canlı altyazı açık");
        if (_c.LiveScreenRunning) parts.Add("Tüm ekran sürekli çevriliyor");
        if (_c.OverlayHidden) parts.Add("Katman gizli");
        if (_c.Keyer is not null) parts.Add("Keyer açık");
        bool active = parts.Count > 0;
        ModeText.Text = active ? string.Join("  •  ", parts) : "Beklemede";
        ModeDot.Fill = active ? Teal : Idle;
        var game = _c.Games?.CurrentGame;
        HeroDot.Fill = ModeDot.Fill;
        HeroState.Text = (active ? string.Join("  •  ", parts) : "Hazır") + (game is null ? "" : $"  •  Oyun: {game}");
        KeyerButton.Content = _c.Keyer is null ? "Keyer çıkışını aç" : "Keyer çıkışını kapat";
        RefreshRegionText();
        RefreshHome();
    }

    /// <summary>Görünüm sayfasındaki "Altyazı alanı" kartının durum yazısı.</summary>
    private void RefreshAutoRegion()
    {
        AutoRegionText.Text = _c.AutoRegionStatus;
        bool searching = OyunCevirmen.Core.Pipeline.RegionLearner.ShouldSearch(_c.Settings, TimeSpan.Zero) || _c.Settings.ActiveProfile.RegionAuto;
        AutoRegionReset.Visibility = _c.Settings.AutoDetectSubtitle && !searching ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AutoRegionToggle_Click(object sender, RoutedEventArgs e)
    {
        _c.SaveSettings();
        RefreshAutoRegion();
    }

    private void AutoRegionReset_Click(object sender, RoutedEventArgs e)
    {
        _c.ResetAutoRegion();
        RefreshRegionText();
    }

    private void RefreshRegionText()
    {
        RefreshRegionUi();
        RefreshAutoRegion();
        var r = _c.Settings.EffectiveRegion;
        RegionText.Text = $"Bölge: sol %{r.Left * 100:0}, üst %{r.Top * 100:0}, sağ %{r.Right * 100:0}, alt %{r.Bottom * 100:0}" +
                          (_c.Settings.ActiveProfile.Region is not null ? " (profile özel)" : "");
    }

    private void RefreshOcrInfo()
    {
        var langs = WindowsOcr.AvailableLanguages();
        OcrInfo.Text = $"Yüklü Windows OCR dilleri: {(langs.Count == 0 ? "yok" : string.Join(", ", langs))}." +
                       (WindowsOcr.HasEnglish() ? "" : " İngilizce paketi kurulursa okuma iyileşir.") +
                       $"  PaddleOCR modelleri: {(PaddleOcr.ModelsPresent() ? "indirilmiş" : "indirilmemiş")}.";
    }

    // ===================== Ana sayfa =====================

    private void RefreshAccount()
    {
        var access = _c.Access;
        if (access is not { Enabled: true })
        {
            AccountCard.Visibility = Visibility.Collapsed;
            return;
        }
        AccountCard.Visibility = Visibility.Visible;
        var (title, detail) = access.Describe();
        AccountTitle.Text = title;
        AccountDetail.Text = detail;
        AccountButton.Visibility = access.SignedIn ? Visibility.Collapsed : Visibility.Visible;
        SignOutButton.Visibility = access.SignedIn ? Visibility.Visible : Visibility.Collapsed;
        RefreshPsnAccount();
    }

    /// <summary>Hesap kartının sağ yarısı: PSN'e giriş yapılmışsa hesap adı ve oturum anahtarının (maskeli) durumu.</summary>
    private void RefreshPsnAccount()
    {
        var rp = _c.Settings.RemotePlay;
        if (_c.Presence.Enabled)
        {
            PsnAccountTitle.Text = "PSN: " + (rp.PresenceOnlineId.Length > 0 ? rp.PresenceOnlineId : "hesap bağlı");
            var status = _c.Presence.Status;
            PsnAccountDetail.Text = $"Oturum anahtarı: {_c.Presence.TokenHint()} · etkin" + (status.Length > 0 ? " · " + status : "");
            PsnAccountButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            PsnAccountTitle.Text = "PSN hesabı bağlı değil";
            PsnAccountDetail.Text = _c.RemotePlay.HasAccount
                ? "Oturum anahtarı yok: PS5'te açık oyunu tanımak için bir kez yeniden giriş yap."
                : "Giriş yapınca PS5'te açtığın oyun kendiliğinden tanınır.";
            PsnAccountButton.Content = _c.RemotePlay.HasAccount ? "Yeniden giriş yap" : "PSN ile giriş yap";
            PsnAccountButton.Visibility = Visibility.Visible;
        }
    }

    private void PsnAccount_Click(object sender, RoutedEventArgs e) => PsnPresence_Click(sender, e);

    private void Account_Click(object sender, RoutedEventArgs e) => _c.Access?.RequestLogin();

    private async void SignOut_Click(object sender, RoutedEventArgs e)
    {
        if (_c.Access is null) return;
        if (MessageBox.Show(this, "Hesaptan çıkış yapılsın mı?", "Oyun Çevirmen", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        await _c.Access.SignOutAsync();
        RefreshAccount();
        // Hesap zorunlu: yeniden giriş yapılmazsa uygulama kapanır.
        if (!_c.Access.EnsureSignedIn() && Application.Current is App app) app.Quit();
    }

    private void GoProfiles_Click(object sender, RoutedEventArgs e) => SelectTab("profil");
    // Pencere gizlenmez, görev çubuğuna küçülür: kapandı sanılmasın, oradan geri açılabilsin.
    private void BtnScreen_Click(object sender, RoutedEventArgs e)
    {
        // Açıkken basılırsa yalnızca kapatır; pencereyi küçültmeye gerek yok.
        if (_c.LiveScreenRunning || _c.ScreenShown) { _ = _c.ToggleScreenAsync(); return; }
        StepAside();
        _ = DelayThen(() => _c.ToggleScreenAsync());
    }
    private void BtnLive_Click(object sender, RoutedEventArgs e) => _c.ToggleLive();
    private void BtnLiveScreen_Click(object sender, RoutedEventArgs e) => _c.ToggleLiveScreen();
    private void BtnVision_Click(object sender, RoutedEventArgs e) { StepAside(); _ = DelayThen(() => _c.VisionAsync()); }

    private void StepAside()
    {
        WindowState = WindowState.Minimized;
        _c.Status($"Pencere görev çubuğuna küçültüldü. Oyunda {_c.Settings.HotkeyScreen} ile çevirebilirsiniz.");
    }
    private void BtnRegion_Click(object sender, RoutedEventArgs e) { Hide(); _ = DelayThen(async () => { await _c.SelectRegionAsync(); Show(); RefreshRegionText(); }); }
    private void BtnSample_Click(object sender, RoutedEventArgs e) => _c.ShowSample();

    private static async Task DelayThen(Func<Task> action)
    {
        await Task.Delay(450); // pencere küçülürken yakalamaya girmesin
        await action();
    }

    private void CopyLast_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_c.LastTranslation)) Clipboard.SetText(_c.LastTranslation);
    }

    // ===================== Kaynak =====================

    private void Source_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _c.Settings.Source = SrcWindow.IsChecked == true ? CaptureSourceKind.Window : CaptureSourceKind.Screen;
    }

    private void StreamOverlay_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || StreamOverlayBox.SelectedIndex < 0) return;
        _c.Settings.StreamOverlay = (StreamOverlayMode)StreamOverlayBox.SelectedIndex;
        _c.SaveSettings(); // kaydeder ve katmanın yayında görünürlüğünü hemen uygular
    }

    private void Monitor_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || MonitorBox.SelectedIndex < 0) return;
        _c.Settings.MonitorIndex = MonitorBox.SelectedIndex;
    }

    private void RefreshWindowList()
    {
        var current = _c.Settings.WindowTitle;
        WindowBox.ItemsSource = ScreenCapture.ListWindows().Select(w => w.Title).Distinct().ToList();
        WindowBox.Text = current;
    }

    private void RefreshWindows_Click(object sender, RoutedEventArgs e) => RefreshWindowList();

    private void OpenRemotePlay_Click(object sender, RoutedEventArgs e) => SystemCheck.Open("https://remoteplay.dl.playstation.net/remoteplay/");

    private void OpenChiaki_Click(object sender, RoutedEventArgs e) => SystemCheck.Open("https://github.com/chiaki-ng/chiaki-ng/releases/latest");

    private void FindPs5_Click(object sender, RoutedEventArgs e)
    {
        var w = ScreenCapture.FindConsoleWindow();
        if (w is null)
        {
            AddLog("PS Remote Play / chiaki-ng / yakalama kartı penceresi bulunamadı. Önce uygulamayı açıp PS5'e bağlanın.");
            return;
        }
        _c.Settings.Source = CaptureSourceKind.Window;
        _c.Settings.WindowTitle = w.Title;
        _loading = true;
        SrcWindow.IsChecked = true;
        WindowBox.Text = w.Title;
        _loading = false;
        _c.SaveSettings();
        RefreshSummary();
        AddLog($"Kaynak: '{w.Title}' penceresi.");
    }

    private void RegionPreset_Click(object sender, RoutedEventArgs e)
    {
        var p = ((string)((Button)sender).Tag).Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        SetRegion(new TextBox(p[0], p[1], p[2], p[3]));
        _c.SaveSettings();
        RefreshRegionText();
    }

    /// <summary>Okuma bölgesini değiştirir: etkin profilin kendi bölgesi varsa onu, yoksa genel bölgeyi. Canlı okuma bir sonraki karede yenisini kullanır.</summary>
    private void SetRegion(TextBox region)
    {
        _c.MarkRegionManual();
        if (_c.Settings.ActiveProfile.Region is not null) _c.Settings.ActiveProfile.Region = region;
        else _c.Settings.Region = region;
    }

    // ===================== Canlı görüntü (uygulama içi önizleme) =====================

    private DispatcherTimer? _previewTimer;
    private bool _previewBusy;
    private bool _previewPaused;
    private bool _previewExcluded;
    private bool _regionSync;

    private void SetupPreview()
    {
        RegionEdit.RegionChanging += r =>
        {
            SetRegion(r);
            RefreshRegionSliders(r);
        };
        RegionEdit.RegionCommitted += r =>
        {
            SetRegion(r);
            _c.SaveSettings();
            RefreshRegionText();
        };
        _previewTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _previewTimer.Tick += (_, _) => _ = PreviewTickAsync();
        StateChanged += (_, _) => UpdatePreviewActive();
        LocationChanged += (_, _) => { if (_previewTimer?.IsEnabled == true) SetExcludedFromCapture(ShouldHideSelfFromPreview()); };
        IsVisibleChanged += (_, _) => UpdatePreviewActive();
        RefreshRegionUi();
        UpdatePreviewActive();
    }

    private bool PreviewWanted =>
        !_previewPaused && IsVisible && WindowState != WindowState.Minimized
        && (Tabs.SelectedItem is TabItem { Tag: "kaynak" } || Tabs.SelectedItem is TabItem { Tag: "ana" } && !_c.Settings.HideHomePreview);

    /// <summary>Kareler hangi önizlemeye gitsin: ana sayfadaysa oradaki salt okunur görünüme.</summary>
    private RegionEditor ActivePreview => Tabs.SelectedItem is TabItem { Tag: "ana" } ? HomePreview : RegionEdit;

    private void UpdatePreviewActive()
    {
        if (_previewTimer is null) return;
        bool on = PreviewWanted;
        if (on && !_previewTimer.IsEnabled) { _previewTimer.Start(); _ = PreviewTickAsync(); }
        else if (!on && _previewTimer.IsEnabled) _previewTimer.Stop();
        SetExcludedFromCapture(on && ShouldHideSelfFromPreview());
        PreviewPause.Content = _previewPaused ? "Sürdür" : "Duraklat";
        if (!on) SetPreviewState(live: false, _previewPaused ? "DURAKLATILDI" : "CANLI GÖRÜNTÜ", null);
    }

    /// <summary>
    /// Kaynak bu pencerenin durduğu monitörse, önizleme açıkken pencere ekran yakalamaya girmesin: görüntüde pencerenin
    /// kendisi değil arkasındaki oyun görünür ("ayna içinde ayna" olmaz). Pencere kaynağında (PrintWindow) gerekmez.
    /// Parsec, OBS gibi bir yayın programı açıkken yapılmaz: yoksa uygulama o yayında görünmez olur.
    /// </summary>
    private bool ShouldHideSelfFromPreview()
    {
        if (_c.Settings.Source != CaptureSourceKind.Screen) return false;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !Native.Win32.GetWindowRect(hwnd, out var me)) return false;
        if (!_c.DefaultTarget().Bounds.Intersects(me)) return false;
        // Süreç listesi pencere sürüklenirken her harekette taranmasın.
        if (DateTime.UtcNow - _streamCheckedAt > TimeSpan.FromSeconds(3))
        {
            _streamRunning = AppController.RunningStreamingApp() is not null;
            _streamCheckedAt = DateTime.UtcNow;
        }
        return !_streamRunning;
    }

    private DateTime _streamCheckedAt;
    private bool _streamRunning;

    private void SetExcludedFromCapture(bool exclude)
    {
        if (exclude == _previewExcluded) return;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        if (Native.Win32.SetWindowDisplayAffinity(hwnd, exclude ? Native.Win32.WDA_EXCLUDEFROMCAPTURE : Native.Win32.WDA_NONE))
            _previewExcluded = exclude;
    }

    private async Task PreviewTickAsync()
    {
        if (_previewBusy || !PreviewWanted) return;
        _previewBusy = true;
        try
        {
            var (bitmap, name, error) = await Task.Run(() =>
            {
                var target = _c.ResolveTarget(out var err);
                if (target is null) return ((BitmapSource?)null, "", err);
                var frame = ScreenCapture.Capture(target);
                if (frame.Width > 1280) frame = frame.Scale(1280.0 / frame.Width);
                var bmp = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null, frame.Pixels, frame.Stride);
                bmp.Freeze();
                return (bmp, target.IsWindow ? $"{target.Name} — {target.Bounds.Width}×{target.Bounds.Height}" : target.Name.Replace('x', '×'), "");
            });
            if (!PreviewWanted) return;
            if (bitmap is not null)
            {
                ActivePreview.SetFrame(bitmap);
                SetPreviewState(live: true, "CANLI GÖRÜNTÜ", name);
            }
            else
            {
                ActivePreview.SetEmpty("Görüntü yok", error);
                SetPreviewState(live: false, "GÖRÜNTÜ YOK", null);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Canlı görüntü", ex);
            ActivePreview.SetEmpty("Görüntü alınamadı", ex.Message);
            SetPreviewState(live: false, "GÖRÜNTÜ YOK", null);
        }
        finally { _previewBusy = false; }
    }

    private void SetPreviewState(bool live, string title, string? source)
    {
        PreviewDot.Fill = new SolidColorBrush(live ? Color.FromRgb(0x4A, 0xDE, 0x80) : Color.FromRgb(0x6B, 0x78, 0x8C));
        PreviewTitle.Text = title;
        if (source is not null) CaptureSourceText.Text = source;
        else if (!live) CaptureSourceText.Text = "";
        SetHomePreviewState(live, title, source);
    }

    /// <summary>Yalnız ekran görüntüsü aracı için: görüntü yokken ana sayfanın hâli.</summary>
    internal void ShowPreviewEmpty()
    {
        _previewPaused = true;
        UpdatePreviewActive();
        HomePreview.SetEmpty("Görüntü yok", "");
        SetPreviewState(live: false, "GÖRÜNTÜ YOK", null);
    }

    /// <summary>Yalnız ekran görüntüsü aracı için: canlı yakalama yerine verilen kareyi gösterir.</summary>
    internal void ShowPreviewFrame(BitmapSource frame, string source)
    {
        _previewPaused = true;
        UpdatePreviewActive();
        RegionEdit.SetFrame(frame);
        HomePreview.SetFrame(frame);
        SetPreviewState(live: true, "CANLI GÖRÜNTÜ", source);
    }

    private void PreviewPause_Click(object sender, RoutedEventArgs e)
    {
        _previewPaused = !_previewPaused;
        UpdatePreviewActive();
    }

    private void GoRegion_Click(object sender, RoutedEventArgs e) => SelectTab("kaynak");

    // ===================== Ayrı altyazı penceresi (ikinci ekran, kasa ekranı) =====================

    private void SetupSubtitleWindowUi()
    {
        ScreenMap.BoxMoving += r => PlaceSubtitleWindow(r, save: false);
        ScreenMap.BoxCommitted += r => PlaceSubtitleWindow(r, save: true);
        _c.SubtitleWindowPlaced += () => Dispatcher.InvokeAsync(RefreshScreenMap);
        RefreshScreenMap();
    }

    // ===================== Çevrimiçi sayaç =====================

    private void RefreshOnline()
    {
        var counter = _c.Counter;
        int extra = CounterConfig.UntrackedUsers;
        if (counter.Online is null && extra <= 0)
        {
            OnlinePanel.Visibility = Visibility.Collapsed;
            return;
        }
        var tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
        int online = extra + (counter.Online ?? 0);
        OnlineCount.Text = online.ToString("N0", tr);
        if (counter.Online is null) OnlineDay.Visibility = Visibility.Collapsed;
        else
        {
            OnlineDay.Text = $"24 saatte {(extra + (counter.Day ?? counter.Online.Value)).ToString("N0", tr)} kişi kullandı";
            OnlineDay.Visibility = Visibility.Visible;
        }
        OnlinePanel.Visibility = Visibility.Visible;
    }

    private void GoSubtitleWindow_Click(object sender, RoutedEventArgs e) => SelectTab("gorunum");

    private void RefreshScreenMap()
    {
        var monitors = ScreenCapture.Monitors();
        var w = _c.Settings.SubtitleWindow;
        ScreenMap.Monitors = monitors;
        ScreenMap.BoxActive = w.Enabled;
        ScreenMap.Box = SubtitleWindow.EnsurePlacement(w);
        var names = monitors.Select(m => m.Name).ToList();
        if (SubWinMonitor.ItemsSource is not List<string> old || !old.SequenceEqual(names))
        {
            int cx = w.X + w.Width / 2, cy = w.Y + w.Height / 2;
            int host = monitors.ToList().FindIndex(m => cx >= m.Bounds.Left && cx < m.Bounds.Right && cy >= m.Bounds.Top && cy < m.Bounds.Bottom);
            SubWinMonitor.ItemsSource = names;
            SubWinMonitor.SelectedIndex = Math.Max(0, host);
        }
        bool editing = _c.SubtitleWin?.Editing == true;
        SubWinEdit.Content = editing ? "Yerleştirmeyi bitir (kilitle)" : "Pencereyi ekranda taşı";
    }

    /// <summary>Haritadan gelen yeni yer: pencereyi oraya taşır. Kutu sürüklendiyse ayrı pencere kendiliğinden açılır.</summary>
    private void PlaceSubtitleWindow(RECT r, bool save)
    {
        var w = _c.Settings.SubtitleWindow;
        (w.X, w.Y, w.Width, w.Height) = (r.Left, r.Top, r.Width, r.Height);
        if (!w.Enabled)
        {
            w.Enabled = true;
            _loading = true;
            SubWinToggle.IsChecked = true;
            _loading = false;
            save = true;
        }
        if (save)
        {
            _c.SaveSettings(); // pencereyi açar / yerine koyar
            RefreshScreenMap();
        }
        else _c.SubtitleWin?.ApplyPlacement();
    }

    private void SubWin_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Dispatcher.BeginInvoke(() =>
        {
            _c.SaveSettings();
            _c.Overlay.RefreshSubtitle();
            RefreshScreenMap();
            RefreshSubtitlePreview();
            RefreshHomeSub();
            RefreshShowOn();
        });
    }

    private void SubWinStyle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        // Bağlama değeri yazdıktan sonra: hem gerçek pencere hem alttaki önizleme anında değişsin.
        Dispatcher.BeginInvoke(() => { _c.SubtitleWin?.ApplyStyle(); _c.SubtitleWin?.Update(); RefreshSubtitlePreview(); RefreshHomeSub(); });
    }

    private void SubWinEdit_Click(object sender, RoutedEventArgs e)
    {
        var w = _c.Settings.SubtitleWindow;
        if (!w.Enabled)
        {
            w.Enabled = true;
            _loading = true;
            SubWinToggle.IsChecked = true;
            _loading = false;
            _c.SaveSettings();
        }
        if (_c.SubtitleWin is { } win) win.SetEditing(!win.Editing);
        RefreshScreenMap();
        RefreshHomeSub();
    }

    private RECT? SelectedSubWinMonitor()
    {
        var monitors = ScreenCapture.Monitors();
        return SubWinMonitor.SelectedIndex >= 0 && SubWinMonitor.SelectedIndex < monitors.Count ? monitors[SubWinMonitor.SelectedIndex].Bounds : null;
    }

    private void SubWinFill_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedSubWinMonitor() is { } m) PlaceSubtitleWindow(m, save: true);
    }

    private void SubWinStrip_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedSubWinMonitor() is not { } m) return;
        int w = (int)(m.Width * 0.8), h = Math.Max(80, (int)(m.Height * 0.18));
        int x = m.Left + (m.Width - w) / 2, y = m.Bottom - h - (int)(m.Height * 0.04);
        PlaceSubtitleWindow(new RECT(x, y, x + w, y + h), save: true);
    }

    /// <summary>Bölge düzenleyiciyi ve kaydırıcıları ayardaki bölgeye eşitler.</summary>
    private void RefreshRegionUi()
    {
        var r = _c.Settings.EffectiveRegion;
        RegionEdit.Region = r;
        HomePreview.Region = r;
        RefreshRegionSliders(r);
    }

    private void RefreshRegionSliders(TextBox r)
    {
        _regionSync = true;
        try
        {
            RegTop.Value = r.Top * 100;
            RegBottom.Value = r.Bottom * 100;
            RegLeft.Value = r.Left * 100;
            RegRight.Value = r.Right * 100;
            RegTopText.Text = $"%{r.Top * 100:0}";
            RegBottomText.Text = $"%{r.Bottom * 100:0}";
            RegLeftText.Text = $"%{r.Left * 100:0}";
            RegRightText.Text = $"%{r.Right * 100:0}";
        }
        finally { _regionSync = false; }
    }

    private void RegionSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_regionSync || _loading || RegTopText is null) return;
        const double gap = 2;
        double top = RegTop.Value, bottom = RegBottom.Value, left = RegLeft.Value, right = RegRight.Value;
        // Kaydırılan kenar karşı kenarı geçemez.
        if (ReferenceEquals(sender, RegTop)) top = Math.Min(top, bottom - gap);
        else if (ReferenceEquals(sender, RegBottom)) bottom = Math.Max(bottom, top + gap);
        else if (ReferenceEquals(sender, RegLeft)) left = Math.Min(left, right - gap);
        else right = Math.Max(right, left + gap);
        var r = new TextBox(left / 100, top / 100, right / 100, bottom / 100);
        SetRegion(r);
        RefreshRegionText();
    }

    private void Ocr_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _c.ResetOcr();
        if (_c.Settings.Ocr == OcrEngineKind.Paddle && !PaddleOcr.ModelsPresent())
        {
            AddLog("PaddleOCR modelleri indiriliyor (~15 MB); inene kadar Windows OCR okur.");
            _c.EnsurePaddleModels();
        }
    }

    private void OcrLang_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _c.Settings.OcrLanguage = OcrLangBox.SelectedItem is string l && l != "Otomatik" ? l : "";
        _c.ResetOcr();
    }

    private async void InstallOcrLang_Click(object sender, RoutedEventArgs e)
    {
        AddLog("İngilizce OCR paketi kuruluyor (Windows izin isteyecek)…");
        await SystemCheck.RunElevatedPowerShell($"Add-WindowsCapability -Online -Name '{SystemCheck.OcrCapability}'; Start-Sleep 3");
        AddLog(WindowsOcr.HasEnglish() ? "İngilizce OCR hazır." : "Kurulum tamamlandıysa uygulamayı yeniden başlatın.");
        _c.ResetOcr();
        RefreshOcrInfo();
    }

    private async void DownloadPaddle_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await PaddleOcr.DownloadAsync(new Progress<string>(AddLog), CancellationToken.None);
            _c.ResetOcr();
        }
        catch (Exception ex) { AddLog("İndirilemedi: " + ex.Message); }
        RefreshOcrInfo();
    }

    // ===================== Çeviri =====================

    private void RefreshLocalInfo()
    {
        bool present = Translation.MarianTranslator.ModelsPresent();
        LocalDownloadButton.Visibility = present ? Visibility.Collapsed : Visibility.Visible;
        var gpu = Native.GpuAdapters.Best();
        var card = gpu is null ? "Uygun ekran kartı bulunamadı." : $"Kullanılacak kart: {gpu.Name} ({gpu.DedicatedMemory / 1073741824.0:0} GB).";
        LocalInfo.Text = present
            ? (_c.Local.IsLoaded ? $"Hazır ve yüklü. {card}" : $"Model indirilmiş. İlk çeviride ekran kartına yüklenir (2-3 sn). {card}")
            : $"Model indirilmemiş. {card}";
    }

    private bool _localDownloading;

    private async void DownloadLocal_Click(object sender, RoutedEventArgs e)
    {
        if (_localDownloading) return;
        _localDownloading = true;
        LocalDownloadButton.IsEnabled = false;
        LocalProgress.Visibility = Visibility.Visible;
        try
        {
            await Translation.MarianTranslator.DownloadAsync(new Progress<(string Text, double Fraction)>(p =>
            {
                LocalInfo.Text = p.Text;
                LocalProgress.Value = p.Fraction;
            }), CancellationToken.None);
            AddLog("Yerel çeviri modeli indirildi.");
            _ = _c.Local.WarmUpAsync().ContinueWith(_ => Dispatcher.InvokeAsync(RefreshLocalInfo));
        }
        catch (Exception ex)
        {
            LocalInfo.Text = "İndirilemedi: " + ex.Message + " (Tekrar basınca kaldığı dosyadan sürer.)";
        }
        finally
        {
            _localDownloading = false;
            LocalDownloadButton.IsEnabled = true;
            LocalProgress.Visibility = Visibility.Collapsed;
            if (Translation.MarianTranslator.ModelsPresent()) RefreshLocalInfo();
        }
    }

    private async void TestLocal_Click(object sender, RoutedEventArgs e)
    {
        if (!Translation.MarianTranslator.ModelsPresent()) { LocalInfo.Text = "Önce modeli indirin."; return; }
        LocalInfo.Text = _c.Local.IsLoaded ? "Çevriliyor…" : "Model ekran kartına yükleniyor…";
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await _c.Local.WarmUpAsync();
            var load = sw.ElapsedMilliseconds;
            sw.Restart();
            var r = await _c.Local.TranslateAsync(["The bridge collapsed last winter. We'll have to wade across the river."], Core.Translation.TranslationContext.Default, CancellationToken.None);
            LocalInfo.Text = $"“{r[0]}”  ({sw.ElapsedMilliseconds} ms{(load > 200 ? $", yükleme {load} ms" : "")}, {_c.Local.DisplayName})";
        }
        catch (Exception ex) { LocalInfo.Text = "Hata: " + ex.Message; }
    }

    private void UseLocal_Click(object sender, RoutedEventArgs e)
    {
        if (!Translation.MarianTranslator.ModelsPresent()) { LocalInfo.Text = "Önce modeli indirin."; return; }
        MainEngineBox.SelectedValue = nameof(EngineKind.LocalGpu);
        _c.Settings.MainEngine = EngineKind.LocalGpu;
        _c.SaveSettings();
        RefreshSummary();
        _ = _c.Local.WarmUpAsync().ContinueWith(_ => Dispatcher.InvokeAsync(RefreshLocalInfo));
        AddLog("Ana çeviri motoru: yerel çeviri (ekran kartı).");
    }

    private void GeminiKey_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _c.Settings.GeminiApiKeyProtected = Secrets.Protect(GeminiKey.Password);
        AnyChanged(sender, e);
    }

    private void OpenAiKey_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _c.Settings.OpenAiKeyProtected = Secrets.Protect(OpenAiKey.Password);
        AnyChanged(sender, e);
    }

    private void GetGeminiKey_Click(object sender, RoutedEventArgs e) => SystemCheck.Open("https://aistudio.google.com/apikey");

    private async void GeminiModels_Click(object sender, RoutedEventArgs e)
    {
        _c.SaveSettings();
        try
        {
            var models = await _c.Gemini.ListModelsAsync(CancellationToken.None);
            var current = _c.Settings.GeminiModel;
            GeminiModelBox.ItemsSource = models;
            GeminiModelBox.Text = current;
            GeminiInfo.Text = $"{models.Count} model bulundu. Hızlı ve ucuz olanlar adında 'flash' geçenlerdir.";
        }
        catch (Exception ex) { GeminiInfo.Text = ex.Message; }
    }

    private async void TestGemini_Click(object sender, RoutedEventArgs e) => GeminiInfo.Text = await TestEngine(_c.Gemini);

    private async Task<string> TestEngine(ITranslator engine)
    {
        _c.SaveSettings();
        var sw = Stopwatch.StartNew();
        try
        {
            var r = await engine.TranslateAsync(new[] { "Hold on, partner. We've got company — get to the wagon!" },
                _c.Translation.ContextFor(_c.Settings), CancellationToken.None);
            return $"Çalışıyor ({sw.ElapsedMilliseconds} ms): {r[0]}";
        }
        catch (Exception ex) { return "Hata: " + ex.Message; }
    }

    private void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        _c.Cache.Clear(_c.Settings.ActiveProfileId);
        RefreshSummary();
    }

    // ===================== Profiller =====================

    private GameProfile? SelectedProfile => ProfileList.SelectedItem as GameProfile;

    private void ProfileList_Changed(object sender, SelectionChangedEventArgs e)
    {
        ProfileEditor.DataContext = SelectedProfile;
        ProfileEditor.IsEnabled = SelectedProfile is not null;
        ShowPackFor(SelectedProfile);
    }

    // ===================== Hazır yamalar =====================

    /// <summary>Sağdaki "Bu oyunun yaması" kartını doldurur, soldaki listede o yamayı işaretler.</summary>
    private void ShowPackFor(GameProfile? p)
    {
        if (p is null) { PackTitle.Text = "Oyun seçilmedi"; PackInfo.Text = ""; return; }
        var path = p.PackPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            PackTitle.Text = "Yama yok";
            PackInfo.Text = "Soldaki listeden bir yama seçip 'Soldaki yamayı uygula'ya basın ya da yamaya çift tıklayın. Yama yoksa çeviri motoru kullanılır.";
            PackList.SelectedItem = null;
            return;
        }
        var entry = _c.AvailablePacks.FirstOrDefault(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
        PackTitle.Text = entry?.GameTitle ?? Path.GetFileName(path);
        bool active = p.Id == _c.Settings.ActiveProfileId;
        if (!File.Exists(path)) PackInfo.Text = "Yama dosyası bulunamadı: " + path;
        else if (active && string.Equals(_c.Packs.LoadedPath, path, StringComparison.OrdinalIgnoreCase) && _c.Packs.Count > 0)
            PackInfo.Text = $"Yüklü ve kullanımda · {_c.Packs.Count:N0} satır" + (_c.Packs.ExtraCount > 0 ? $" ({_c.Packs.ExtraCount:N0} ek satır dahil)" : "");
        else if (active) PackInfo.Text = "Yükleniyor…";
        else PackInfo.Text = "Bu oyun açılınca (ya da 'Bu oyunu şimdi kullan'a basınca) yüklenecek.";
        if (entry is not null && PackList.Items.Contains(entry)) { PackList.SelectedItem = entry; PackList.ScrollIntoView(entry); }
    }

    private void RefreshPackList()
    {
        var all = _c.RefreshPacks();
        // Ana yaması olan "ek satırlar" havuzları ayrıca listelenmez: ana yamayla birlikte yüklenir.
        var merged = all.Where(m => !m.IsPool).SelectMany(m => PackCatalog.PoolsFor(all, m)).ToHashSet();
        var shown = all.Where(p => !merged.Contains(p)).ToList();
        PackList.ItemsSource = shown;
        PackEmpty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowPackFor(SelectedProfile);
    }

    private void UsePack_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is null) return;
        if (PackList.SelectedItem is not PackEntry pack) { PackInfo.Text = "Önce soldaki listeden bir yama seçin."; return; }
        var msg = _c.AttachPack(SelectedProfile, pack.Path);
        AddLog($"'{SelectedProfile.Name}' için yama: {pack.GameTitle}. {msg}");
        ShowPackFor(SelectedProfile);
        RefreshSummary();
    }

    private void RemovePack_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is null) return;
        _c.AttachPack(SelectedProfile, null);
        ShowPackFor(SelectedProfile);
        RefreshSummary();
    }

    private async void AddPack_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Hazır yama ekle",
            Filter = "Çeviri yaması (*.json;*.json.gz;*.gz)|*.json;*.json.gz;*.gz|Tüm dosyalar|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;
        var file = dlg.FileName;
        PackInfo.Text = "Yama denetleniyor…";
        try
        {
            var test = new PackLibrary();
            await Task.Run(() => test.Load(file));
            Directory.CreateDirectory(AppController.OwnPackFolder);
            var target = Path.Combine(AppController.OwnPackFolder, Path.GetFileName(file));
            if (!string.Equals(Path.GetFullPath(file), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                File.Copy(file, target, overwrite: true);
            RefreshPackList();
            var added = _c.AvailablePacks.FirstOrDefault(x => string.Equals(x.Path, target, StringComparison.OrdinalIgnoreCase));
            if (added is not null) { PackList.SelectedItem = added; PackList.ScrollIntoView(added); }
            PackInfo.Text = $"Eklendi: {test.Title} ({test.Count:N0} satır). Bu oyuna bağlamak için 'Soldaki yamayı uygula'ya basın.";
        }
        catch (Exception ex)
        {
            PackInfo.Text = "Yama okunamadı: " + ex.Message;
        }
    }

    private void OpenPackFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppController.OwnPackFolder);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{AppController.OwnPackFolder}\"") { UseShellExecute = true });
    }

    /// <summary>Ana sayfadaki "Hazır Yama Seç": seçilen yama etkin oyuna bağlanır ve hemen yüklenir.</summary>
    private void PickPackPopup_Click(object sender, RoutedEventArgs e)
    {
        var profile = _c.Settings.ActiveProfile;
        var packs = _c.AvailablePacks.Count > 0 ? _c.AvailablePacks : _c.RefreshPacks();
        var dlg = new PackPickerDialog(this, packs, profile.PackPath, profile.Name, _c.Settings.SharePoolLines, AppController.ManualIdentity(profile)?.Title);
        dlg.ShowDialog();
        if (dlg.NewGameTitle is { } title)
        {
            var (game, found) = _c.AddManualGame(profile, title);
            if (game is null) return;
            _c.Status(found is not null
                ? $"{game.Title} için hazır yama bulundu ve bağlandı: {found.GameTitle}."
                : $"Yeni oyun: {game.Title}. Çevrilen yeni satırlar bu adla topluluk havuzuna gider; her gece çevrilir.", overlaySeconds: 5);
            AddLog($"'{profile.Name}' için yeni oyun: {game.Title}" + (found is null ? "" : $" (yama: {found.GameTitle})"));
            if (SelectedProfile?.Id == profile.Id) ShowPackFor(profile);
            RefreshSummary();
            RefreshHome();
            return;
        }
        if (dlg.Selected is not { } pack) return;
        // Listeden yama seçildi: elle yazılan oyun adı artık gerekmez (satırlar yamanın oyunuyla havuza gider).
        profile.ManualGame = null;
        profile.ManualGameSince = null;
        var msg = _c.AttachPack(profile, pack.Path);
        AddLog($"'{profile.Name}' için yama: {pack.GameTitle}. {msg}");
        if (SelectedProfile?.Id == profile.Id) ShowPackFor(profile);
        RefreshSummary();
        RefreshHome();
    }

    /// <summary>"Hazır Yamaları Güncelle" (ana sayfa ve Hazır Yamalar): depoyu tarar, sonucu açılır pencerede gösterir.</summary>
    private async void SyncPacksPopup_Click(object sender, RoutedEventArgs e)
    {
        SyncPacksButton.IsEnabled = HomeSyncPacks.IsEnabled = false;
        PackSyncText.Text = "Yama listesi denetleniyor…";
        var r = await PackSyncDialog.RunAsync(this, _c);
        HomeSyncPacks.IsEnabled = true;
        RefreshPackList();
        RefreshPackSync();
        if (r is not null) AddLog(r.Message);
    }

    /// <summary>"Yamaları Tara ve Güncelle" altındaki durum satırı ve ilerleme çubuğu.</summary>
    private void RefreshPackSync()
    {
        var store = _c.Store;
        SyncPacksButton.IsEnabled = !store.Busy;
        if (_c.PackSyncProgress is { } p)
        {
            PackSyncBar.Visibility = Visibility.Visible;
            PackSyncBar.Value = p.Percent;
            PackSyncText.Text = HomeSyncText.Text = $"İndiriliyor: {p.Title} %{p.Percent}";
            return;
        }
        PackSyncBar.Visibility = Visibility.Collapsed;
        if (store.Busy) { PackSyncText.Text = HomeSyncText.Text = "Yama listesi denetleniyor…"; return; }
        if (store.LastResult is not { } r) { PackSyncText.Text = HomeSyncText.Text = "Yamalar birazdan denetlenecek."; return; }
        var ago = DateTime.Now - store.LastCheck!.Value;
        var when = ago.TotalMinutes < 1 ? "az önce" : ago.TotalHours < 1 ? $"{(int)ago.TotalMinutes} dk önce" : $"{(int)ago.TotalHours} saat önce";
        int games = _c.AvailablePacks.Count(x => !x.IsPool);
        PackSyncText.Text = r.Ok ? $"Son denetim: {when} · {games} oyun yaması" : $"{r.Message} (son deneme: {when})";
        HomeSyncText.Text = r.Ok ? $"Son denetim {when} · {games} oyun · 3 saatte bir kendiliğinden" : $"Denetlenemedi ({when}) · yeniden dene";
    }

    private void NewProfile_Click(object sender, RoutedEventArgs e)
    {
        var p = new GameProfile { Name = "Yeni oyun" };
        _c.Settings.Profiles.Add(p);
        RefreshProfileLists();
        ProfileList.SelectedItem = p;
        _c.SaveSettings();
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        var p = SelectedProfile;
        if (p is null || _c.Settings.Profiles.Count <= 1) return;
        if (MessageBox.Show(this, $"'{p.Name}' profili silinsin mi?", "Oyun Çevirmen", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _c.Settings.Profiles.Remove(p);
        // Algılanmış bir oyunun profili silindiyse o oyun için yeniden profil açılmasın.
        foreach (var proc in p.Processes)
            if (!_c.Settings.IgnoredGameProcesses.Contains(proc, StringComparer.OrdinalIgnoreCase)) _c.Settings.IgnoredGameProcesses.Add(proc);
        if (_c.Settings.ActiveProfileId == p.Id) _c.SwitchProfile(_c.Settings.Profiles[0].Id);
        RefreshProfileLists();
        _c.SaveSettings();
    }

    private void RefreshProfileLists()
    {
        var keep = SelectedProfile;
        _loading = true;
        ProfileList.ItemsSource = null;
        ProfileList.ItemsSource = _c.Settings.Profiles;
        ProfileList.SelectedItem = keep is not null && _c.Settings.Profiles.Contains(keep) ? keep : _c.Settings.ActiveProfile;
        _loading = false;
    }

    private void UseProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is null) return;
        _c.SaveSettings();
        _c.SwitchProfile(SelectedProfile.Id);
        RefreshProfileLists();
        ProfileList.SelectedItem = _c.Settings.ActiveProfile;
        RefreshSummary();
        RefreshRegionText();
    }

    private void ProfileRegion_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is null) return;
        SelectedProfile.Region ??= _c.Settings.Region;
        _c.SaveSettings();
        RefreshRegionText();
        AddLog($"'{SelectedProfile.Name}' profiline özel bölge açıldı; Bölge seç ile değiştirin.");
    }

    private void ExportPack_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is null) return;
        var entries = _c.Cache.Entries(SelectedProfile.Id, _c.Settings.TargetLanguage).ToList();
        if (entries.Count == 0) { PackInfo.Text = "Bu profilin önbelleği boş."; return; }
        var dlg = new SaveFileDialog { Title = "Paketi kaydet", FileName = SelectedProfile.Name + ".json", Filter = "JSON (*.json)|*.json" };
        if (dlg.ShowDialog(this) != true) return;
        PackLibrary.Write(dlg.FileName, SelectedProfile.Name, entries);
        PackInfo.Text = $"{entries.Count:N0} satır dışa aktarıldı. Bu dosyayı başkalarıyla paylaşabilirsiniz.";
    }

    // ===================== Kısayollar =====================

    private void ApplyHotkeys_Click(object sender, RoutedEventArgs e)
    {
        _c.SaveSettings(reapplyHotkeys: true);
        HotkeyInfo.Text = _c.HotkeyErrors.Count == 0 ? "Kısayollar uygulandı." : string.Join("\n", _c.HotkeyErrors);
        RefreshSummary();
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static bool AutoStartEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue("OyunCevirmen") is string;
    }

    private void AutoStart_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (AutoStart.IsChecked == true && Environment.ProcessPath is { } exe) k.SetValue("OyunCevirmen", $"\"{exe}\"");
        else k.DeleteValue("OyunCevirmen", false);
    }

    // ===================== PS5 / ikinci ekran =====================

    private void Server_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _c.Settings.ServerEnabled = ServerToggle.IsChecked == true;
        _c.SaveSettings();
        RefreshServerInfo();
    }

    private void RefreshServerInfo()
    {
        var port = _c.Settings.ServerPort;
        var ips = SubtitleServer.LocalAddresses();
        var urls = ips.Select(ip => $"http://{ip}:{port}/ekran").ToList();
        if (!_c.Server.IsRunning)
        {
            UrlList.ItemsSource = new[] { _c.Settings.ServerEnabled ? "Sunucu başlatılamadı: " + _c.Server.LastError : "Sunucu kapalı." };
            QrImage.Source = null;
            return;
        }
        UrlList.ItemsSource = urls.Count > 0 ? urls : new List<string> { $"http://localhost:{port}/ekran" };
        if (urls.Count > 0) QrImage.Source = MakeQr(urls[0]);
    }

    private static BitmapImage MakeQr(string text)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);
        var img = new BitmapImage();
        img.BeginInit();
        img.StreamSource = new MemoryStream(png);
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.EndInit();
        img.Freeze();
        return img;
    }

    private void OpenSecondScreen_Click(object sender, RoutedEventArgs e) =>
        SystemCheck.Open($"http://localhost:{_c.Settings.ServerPort}/ekran");

    private async void Firewall_Click(object sender, RoutedEventArgs e)
    {
        await SystemCheck.AllowFirewall(_c.Settings.ServerPort);
        AddLog("Güvenlik duvarı kuralı eklendi (ev/özel ağ).");
    }

    private void Keyer_Click(object sender, RoutedEventArgs e)
    {
        if (_c.Keyer is not null)
        {
            _c.StopKeyer();
            KeyerInfo.Text = "Keyer çıkışı kapatıldı.";
            return;
        }
        var color = (KeyerColor.SelectedItem as ComboBoxItem)?.Content as string ?? "#00FF00";
        if (KeyerMonitor.SelectedIndex == _c.Settings.MonitorIndex && _c.Settings.Source == CaptureSourceKind.Screen)
        {
            KeyerInfo.Text = "Keyer çıkışı okunan ekranla aynı olamaz. Başka bir monitör seçin.";
            return;
        }
        KeyerInfo.Text = _c.StartKeyer(KeyerMonitor.SelectedIndex, color);
    }

    // ===================== Rehber =====================

    private async void RunChecks_Click(object sender, RoutedEventArgs e) => await RunChecksAsync();

    private async Task RunChecksAsync()
    {
        try
        {
            CheckList.ItemsSource = new[] { new CheckItem { Title = "Denetleniyor…", Detail = "Birkaç saniye sürer.", State = CheckState.Info } };
            CheckList.ItemsSource = await SystemCheck.RunAsync(_c);
        }
        catch (Exception ex) { Log.Error("Sistem kontrolü", ex); }
    }

    private async void CheckAction_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not CheckItem item || item.Action is null) return;
        ((Button)sender).IsEnabled = false;
        try { await item.Action(); }
        catch (Exception ex) { AddLog(item.Title + ": " + ex.Message); }
        _c.ResetOcr();
        await RunChecksAsync();
    }

    private void OpenGuide_Click(object sender, RoutedEventArgs e)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Rehber", "rehber.html");
        if (File.Exists(path)) SystemCheck.Open(path);
        else AddLog("Rehber dosyası bulunamadı.");
    }

    // ===================== Hakkında =====================

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        UpdateInfo.Text = "Denetleniyor…";
        UpdateInfo.Text = await _c.Updater.CheckAndDownloadAsync();
        ApplyUpdate.IsEnabled = _c.Updater.UpdateReady;
        // Kullanıcı kendisi denetledi: yeni sürüm indiyse beklemeden kurulur, uygulama birkaç saniyede yeniden açılır.
        if (_c.Updater.UpdateReady)
        {
            UpdateInfo.Text = $"Yeni sürüm {_c.Updater.PendingVersion} indirildi, kuruluyor; uygulama birkaç saniye içinde yeniden açılacak.";
            await Task.Delay(1500);
            _c.InstallUpdateNow();
        }
    }

    private void ApplyUpdate_Click(object sender, RoutedEventArgs e) => _c.InstallUpdateNow();
    private void OpenLog_Click(object sender, RoutedEventArgs e) { if (File.Exists(Log.PathName)) SystemCheck.Open(Log.PathName); }
    private void OpenData_Click(object sender, RoutedEventArgs e) => SystemCheck.Open(SettingsStore.DataDirectory);

    // ===================== Geliştirici ve öneri kutusu =====================

    private void Instagram_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) => Feedback.OpenInstagram();

    private bool _feedbackSending;

    private void FeedbackText_TextChanged(object sender, TextChangedEventArgs e) =>
        FeedbackSend.IsEnabled = !_feedbackSending && FeedbackText.Text.Trim().Length >= 3;

    private async void FeedbackSend_Click(object sender, RoutedEventArgs e)
    {
        var message = FeedbackText.Text;
        var contact = FeedbackContact.Text;
        var version = $"Oyun Çevirmen {_c.Updater.CurrentVersion}";
        _feedbackSending = true;
        FeedbackSend.IsEnabled = false;
        FeedbackStatus.Text = "Gönderiliyor…";
        try
        {
            await Feedback.SendAsync(message, contact, version, CancellationToken.None);
            FeedbackText.Text = "";
            FeedbackStatus.Text = "Teşekkürler! Mesajın bana ulaştı. 💚";
            Log.Info("Öneri gönderildi.");
        }
        catch (Exception ex)
        {
            Log.Error("Öneri gönderme", ex);
            FeedbackStatus.Text = "Şu an gönderilemedi. E-posta uygulamanda hazır bir ileti açıyorum; oradan gönderebilirsin.";
            Feedback.OpenMailDraft(message, contact, version);
        }
        finally
        {
            _feedbackSending = false;
            FeedbackSend.IsEnabled = FeedbackText.Text.Trim().Length >= 3;
        }
    }
}
