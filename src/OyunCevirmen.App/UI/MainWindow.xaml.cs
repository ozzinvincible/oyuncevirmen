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
            LastTr.Text = _c.LastTranslation;
            LastEn.Text = _c.LastSource;
        });

        if (_c.Access is { } access) access.Changed += () => Dispatcher.InvokeAsync(RefreshAccount);
        // Oyun algılanınca profil açılmış ya da yenisi oluşturulmuş olabilir: listeler ve özet yenilensin.
        _c.PacksChanged += () => Dispatcher.InvokeAsync(() => { ShowPackFor(SelectedProfile); RefreshSummary(); });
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
        _ = RefreshOllamaStatus();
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
        if (Tabs.Template.FindName("PART_SelectedContentPresenter", Tabs) is FrameworkElement page) Motion.PageIn(page);
    }

    private void MoveNavIndicator(bool animate)
    {
        if (Tabs.Template.FindName("Indicator", Tabs) is FrameworkElement indicator
            && Tabs.Template.FindName("NavHost", Tabs) is FrameworkElement host)
            Motion.MoveIndicator(indicator, host, Tabs.SelectedItem as FrameworkElement, animate);
    }

    public void AllowClose() => _allowClose = true;

    protected override void OnClosing(CancelEventArgs e)
    {
        // Kapat düğmesi uygulamayı kapatmaz, simgeye küçültür.
        if (!_allowClose)
        {
            e.Cancel = true;
            if (_saveTimer.IsEnabled) { _saveTimer.Stop(); _c.SaveSettings(); }
            Hide();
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

    private const string PreviewText = "ARTHUR: Acele et, şerif adamları her an burada olabilir!";
    private const string PreviewSource = "ARTHUR: Hurry up, the sheriff's men could be here any minute!";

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

    private void SubPreview_SizeChanged(object sender, SizeChangedEventArgs e) => RefreshSubtitlePreview();

    private void RefreshSubtitlePreview()
    {
        if (SubPreviewArea is null || SubPreviewArea.ActualWidth <= 0) return;
        var s = _c.Settings;
        var st = s.Subtitle;
        double width = SubPreviewArea.ActualWidth;
        double fontSize = Math.Clamp(s.BarFontSize * 0.8 * st.Scale, 10, 90);
        double maxWidth = Math.Max(120, width * Math.Clamp(st.MaxWidthPercent, 20, 100) / 100.0);
        var bubble = SubtitleVisual.Build(st, PreviewText, s.ShowSourceInBar ? PreviewSource : null, fontSize, maxWidth);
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
        _ = RefreshOllamaStatus();
        // Ana sayfa
        HomeProfile.ItemsSource = s.Profiles;
        HomeProfile.SelectedValue = s.ActiveProfileId;
        KeyScreen.Text = s.HotkeyScreen;
        KeyLive.Text = s.HotkeyLive;
        KeyLiveScreen.Text = s.HotkeyLiveScreen;
        KeyVision.Text = s.HotkeyVision;
        KeyRegion.Text = s.HotkeySelectRegion;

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
        EngineSummary.Text = $"Çeviri: {main?.DisplayName ?? "yok"}{(hybrid ? $"\nHızlı ön çeviri: {fast?.DisplayName}" : "")}\nKaynak: {src}\nOCR: {(s.Ocr == OcrEngineKind.Paddle ? "PaddleOCR" : "Windows")}"
                             + (_c.Packs.Count > 0 ? $"\nPaket: {_c.Packs.Title}" : "");
        CacheInfo.Text = $"Bu profilin önbelleğinde {_c.Cache.Count(s.ActiveProfileId):N0} çeviri var.";
        KeyScreen.Text = s.HotkeyScreen;
        KeyLive.Text = s.HotkeyLive;
        KeyLiveScreen.Text = s.HotkeyLiveScreen;
        KeyVision.Text = s.HotkeyVision;
        KeyRegion.Text = s.HotkeySelectRegion;
        RefreshServerInfo();
    }

    private void RefreshState()
    {
        LiveTitle.Text = _c.LiveRunning ? "Canlı altyazıyı durdur" : "Canlı altyazı";
        LiveGlyph.Text = _c.LiveRunning ? "" : "";
        LiveScreenTitle.Text = _c.LiveScreenRunning ? "Canlı tam ekranı durdur" : "Canlı tam ekran";
        ScreenTitle.Text = _c.LiveScreenRunning || _c.ScreenShown ? "Çeviriyi durdur" : "Ekranı çevir";
        LiveScreenGlyph.Text = _c.LiveScreenRunning ? "" : "";
        var parts = new List<string>();
        if (_c.ScreenShown) parts.Add("Ekran çevirisi gösteriliyor");
        if (_c.LiveRunning) parts.Add("Canlı altyazı açık");
        if (_c.LiveScreenRunning) parts.Add("Tüm ekran sürekli çevriliyor");
        if (_c.OverlayHidden) parts.Add("Katman gizli");
        if (_c.Keyer is not null) parts.Add("Keyer açık");
        bool active = parts.Count > 0;
        ModeText.Text = active ? string.Join("  •  ", parts) : "Beklemede";
        ModeDot.Fill = new SolidColorBrush(active ? Color.FromRgb(0x2F, 0xD3, 0xA8) : Color.FromRgb(0x6B, 0x72, 0x80));
        var game = _c.Games?.CurrentGame;
        HeroState.Text = (active ? string.Join("  •  ", parts) : "Hazır") + (game is null ? "" : $"  •  Oyun: {game}");
        KeyerButton.Content = _c.Keyer is null ? "Keyer çıkışını aç" : "Keyer çıkışını kapat";
        RefreshRegionText();
    }

    private void RefreshRegionText()
    {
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
    }

    private void Account_Click(object sender, RoutedEventArgs e) => _c.Access?.RequestLogin();

    private async void SignOut_Click(object sender, RoutedEventArgs e)
    {
        if (_c.Access is null) return;
        if (MessageBox.Show("Hesaptan çıkış yapılsın mı?", "Oyun Çevirmen", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        await _c.Access.SignOutAsync();
        RefreshAccount();
    }

    private void HomeProfile_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || HomeProfile.SelectedValue is not string id || id == _c.Settings.ActiveProfileId) return;
        _c.SwitchProfile(id);
        ProfileList.SelectedItem = _c.Settings.ActiveProfile;
        RefreshSummary();
        RefreshRegionText();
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
        var region = new TextBox(p[0], p[1], p[2], p[3]);
        if (_c.Settings.ActiveProfile.Region is not null) _c.Settings.ActiveProfile.Region = region;
        else _c.Settings.Region = region;
        _c.SaveSettings();
        RefreshRegionText();
    }

    private void Ocr_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _c.ResetOcr();
        if (_c.Settings.Ocr == OcrEngineKind.Paddle && !PaddleOcr.ModelsPresent())
            AddLog("PaddleOCR için önce 'PaddleOCR modellerini indir'e basın.");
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
    private async void TestOllama_Click(object sender, RoutedEventArgs e) => OllamaInfo.Text = await TestEngine(_c.Ollama);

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

    private async void OllamaModels_Click(object sender, RoutedEventArgs e)
    {
        _c.SaveSettings();
        try
        {
            var models = await _c.Ollama.ListModelsAsync(CancellationToken.None);
            OllamaInfo.Text = models.Count == 0 ? "Hiç model indirilmemiş. 'Modeli indir'e basın." : "Kurulu: " + string.Join(", ", models);
            var running = await _c.Ollama.RunningModelsAsync(CancellationToken.None);
            if (running.Count > 0)
                OllamaInfo.Text += "   •   Bellekte: " + string.Join(", ", running.Select(r => $"{r.Name} (%{r.GpuShare * 100:0} ekran kartında)"));
        }
        catch (Exception ex) { OllamaInfo.Text = "Ollama'ya ulaşılamadı: " + ex.Message; }
    }

    private bool _ollamaBusy;

    /// <summary>Ollama kartındaki adım listesini (kurulu / çalışıyor / model) günceller.</summary>
    private async Task RefreshOllamaStatus()
    {
        var model = OllamaSetup.TargetModel(_c.Settings.OllamaModel);
        bool installed = SystemCheck.OllamaInstalled();
        bool running = await _c.Ollama.IsRunningAsync(CancellationToken.None);
        bool hasModel = false;
        if (running)
        {
            try { hasModel = OllamaSetup.HasModel(await _c.Ollama.ListModelsAsync(CancellationToken.None), model); } catch { }
        }
        string Mark(bool ok) => ok ? "✓" : "○";
        OllamaSteps.Text = $"{Mark(installed || running)} Kurulu    {Mark(running)} Çalışıyor    {Mark(hasModel)} Model: {model} ({OllamaSetup.ModelSizeText(model)})";
        if (!_ollamaBusy)
            OllamaSetupText.Text = hasModel ? "Hazır ✓  (tekrar denetle)" : installed || running ? "Kurulumu tamamla" : "Tek tıkla kur ve hazırla";
    }

    private async void SetupOllama_Click(object sender, RoutedEventArgs e)
    {
        if (_ollamaBusy) return;
        _ollamaBusy = true;
        OllamaSetupButton.IsEnabled = false;
        OllamaSetupText.Text = "Hazırlanıyor…";
        OllamaProgress.Visibility = Visibility.Visible;
        OllamaProgress.IsIndeterminate = true;
        try
        {
            _c.SaveSettings();
            var progress = new Progress<(string Text, double Fraction)>(p =>
            {
                OllamaInfo.Text = p.Text;
                OllamaProgress.IsIndeterminate = p.Fraction < 0;
                if (p.Fraction >= 0) OllamaProgress.Value = p.Fraction;
                _ = RefreshOllamaStatus();
            });
            var model = await OllamaSetup.RunAsync(_c.Ollama, _c.Settings.OllamaModel, progress, CancellationToken.None);
            if (_c.Settings.OllamaModel != model)
            {
                _c.Settings.OllamaModel = model;
                OllamaModelBox.Text = model;
                _c.SaveSettings();
            }
            OllamaInfo.Text = "Deneme çevirisi yapılıyor (model ilk kez ekran kartına yükleniyor)…";
            OllamaInfo.Text = await TestEngine(_c.Ollama) + "   Kullanmak için 'Ana motor yap'a basın.";
            AddLog($"Ollama hazır: {model}.");
        }
        catch (Exception ex)
        {
            OllamaInfo.Text = "Tamamlanamadı: " + ex.Message + " Tekrar basınca kaldığı yerden sürer.";
        }
        finally
        {
            _ollamaBusy = false;
            OllamaSetupButton.IsEnabled = true;
            OllamaProgress.Visibility = Visibility.Collapsed;
            await RefreshOllamaStatus();
        }
    }

    private void UseOllama_Click(object sender, RoutedEventArgs e)
    {
        MainEngineBox.SelectedValue = nameof(EngineKind.Ollama);
        _c.Settings.MainEngine = EngineKind.Ollama;
        _c.SaveSettings();
        RefreshSummary();
        AddLog("Ana çeviri motoru: Ollama.");
    }

    private void StartOllama_Click(object sender, RoutedEventArgs e)
    {
        if (!SystemCheck.OllamaInstalled()) { OllamaInfo.Text = "Ollama kurulu değil."; return; }
        SystemCheck.StartOllama();
        OllamaInfo.Text = "Ollama başlatıldı.";
    }

    private async void PullOllama_Click(object sender, RoutedEventArgs e)
    {
        _c.SaveSettings();
        var model = _c.Settings.OllamaModel;
        OllamaProgress.Visibility = Visibility.Visible;
        OllamaProgress.IsIndeterminate = true;
        try
        {
            await _c.Ollama.PullAsync(model, new Progress<(string Status, double Fraction)>(p =>
            {
                OllamaProgress.IsIndeterminate = p.Fraction < 0;
                if (p.Fraction >= 0) OllamaProgress.Value = p.Fraction;
                OllamaInfo.Text = p.Fraction >= 0 ? $"{model}: {p.Status} %{p.Fraction * 100:0}" : $"{model}: {p.Status}";
            }), CancellationToken.None);
            OllamaInfo.Text = $"{model} indirildi ve hazır.";
        }
        catch (Exception ex) { OllamaInfo.Text = "İndirilemedi: " + ex.Message + " (Ollama çalışıyor mu?)"; }
        finally { OllamaProgress.Visibility = Visibility.Collapsed; _ = RefreshOllamaStatus(); }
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
            PackInfo.Text = $"Yüklü ve kullanımda · {_c.Packs.Count:N0} satır" + (_c.Packs.ExtraCount > 0 ? $" ({_c.Packs.ExtraCount:N0} ek satır dahil)" : "") + (entry is null ? "" : $" · {entry.Origin}");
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

    private void RefreshPacks_Click(object sender, RoutedEventArgs e) => RefreshPackList();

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
        if (MessageBox.Show($"'{p.Name}' profili silinsin mi?", "Oyun Çevirmen", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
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
        HomeProfile.ItemsSource = null;
        HomeProfile.ItemsSource = _c.Settings.Profiles;
        HomeProfile.SelectedValue = _c.Settings.ActiveProfileId;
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
    }

    private void ApplyUpdate_Click(object sender, RoutedEventArgs e) => _c.Updater.ApplyAndRestart();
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
