using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using OyunCevirmen.App.Capture;
using OyunCevirmen.App.Ocr;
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
        _c.StatusChanged += msg => Dispatcher.InvokeAsync(() => AddLog(msg));
        _c.TranslationChanged += () => Dispatcher.InvokeAsync(() =>
        {
            LastTr.Text = _c.LastTranslation;
            LastEn.Text = _c.LastSource;
        });

        if (_c.Access is { } access) access.Changed += () => Dispatcher.InvokeAsync(RefreshAccount);

        Loaded += (_, _) =>
        {
            LoadControls();
            RefreshAccount();
            _loading = false;
            if (!_c.Settings.FirstRunDone)
            {
                _c.Settings.FirstRunDone = true;
                _c.SaveSettings();
                SelectTab("rehber");
            }
            _ = RunChecksAsync();
        };
    }

    // ===================== Genel =====================

    public void SelectTab(string tag)
    {
        foreach (TabItem t in Tabs.Items)
            if ((string)t.Tag == tag) { Tabs.SelectedItem = t; break; }
        if (tag == "rehber") _ = RunChecksAsync();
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
        // Ana sayfa
        HomeProfile.ItemsSource = s.Profiles;
        HomeProfile.SelectedValue = s.ActiveProfileId;
        KeyScreen.Text = s.HotkeyScreen;
        KeyLive.Text = s.HotkeyLive;
        KeyLiveScreen.Text = s.HotkeyLiveScreen;
        KeyVision.Text = s.HotkeyVision;
        KeyRegion.Text = s.HotkeySelectRegion;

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
        EngineSummary.Text = $"Çeviri: {main?.DisplayName ?? "yok"}{(hybrid ? $" + hızlı ön çeviri: {fast?.DisplayName}" : "")}   •   Kaynak: {src}   •   OCR: {(s.Ocr == OcrEngineKind.Paddle ? "PaddleOCR" : "Windows")}"
                             + (_c.Packs.Count > 0 ? $"   •   Paket: {_c.Packs.Title}" : "");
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
        LiveTitle.Text = _c.LiveRunning ? "■  Canlı altyazıyı durdur" : "▶  Canlı altyazı";
        LiveScreenTitle.Text = _c.LiveScreenRunning ? "■  Canlı tam ekranı durdur" : "▶  Canlı tam ekran";
        var parts = new List<string>();
        if (_c.ScreenShown) parts.Add("Ekran çevirisi gösteriliyor");
        if (_c.LiveRunning) parts.Add("Canlı altyazı açık");
        if (_c.LiveScreenRunning) parts.Add("Canlı tam ekran açık");
        if (_c.OverlayHidden) parts.Add("Katman gizli");
        if (_c.Keyer is not null) parts.Add("Keyer açık");
        ModeText.Text = parts.Count == 0 ? "Beklemede" : string.Join("  •  ", parts);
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
    private void BtnScreen_Click(object sender, RoutedEventArgs e) { Hide(); _ = DelayThen(() => _c.ToggleScreenAsync()); }
    private void BtnLive_Click(object sender, RoutedEventArgs e) => _c.ToggleLive();
    private void BtnLiveScreen_Click(object sender, RoutedEventArgs e) => _c.ToggleLiveScreen();
    private void BtnVision_Click(object sender, RoutedEventArgs e) { Hide(); _ = DelayThen(() => _c.VisionAsync()); }
    private void BtnRegion_Click(object sender, RoutedEventArgs e) { Hide(); _ = DelayThen(async () => { await _c.SelectRegionAsync(); Show(); RefreshRegionText(); }); }
    private void BtnSample_Click(object sender, RoutedEventArgs e) => _c.ShowSample();

    private static async Task DelayThen(Func<Task> action)
    {
        await Task.Delay(250); // pencere kapanırken yakalamaya girmesin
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

    private void InstallOllama_Click(object sender, RoutedEventArgs e)
    {
        SystemCheck.InstallOllama();
        OllamaInfo.Text = "Kurulum penceresi açıldı. Bitince 'Ollama'yı başlat' ve 'Modeli indir'e basın.";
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
        finally { OllamaProgress.Visibility = Visibility.Collapsed; }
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
        PackInfo.Text = SelectedProfile?.Id == _c.Settings.ActiveProfileId && _c.Packs.Count > 0 ? $"Yüklü: {_c.Packs.Title} ({_c.Packs.Count:N0} satır)" : "";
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
        if (MessageBox.Show($"'{p.Name}' profili silinsin mi?", "Oyun Çevirmen", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _c.Settings.Profiles.Remove(p);
        if (_c.Settings.ActiveProfileId == p.Id) _c.SwitchProfile(_c.Settings.Profiles[0].Id);
        RefreshProfileLists();
        _c.SaveSettings();
    }

    private void RefreshProfileLists()
    {
        _loading = true;
        ProfileList.ItemsSource = null;
        ProfileList.ItemsSource = _c.Settings.Profiles;
        HomeProfile.ItemsSource = null;
        HomeProfile.ItemsSource = _c.Settings.Profiles;
        HomeProfile.SelectedValue = _c.Settings.ActiveProfileId;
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

    private void PickPack_Click(object sender, RoutedEventArgs e) => PickPack(null);

    private void PickGameTranslatorPack_Click(object sender, RoutedEventArgs e)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameTranslator", "packs");
        if (!Directory.Exists(dir)) { PackInfo.Text = "Bu bilgisayarda GameTranslator yama klasörü bulunamadı."; return; }
        PickPack(dir);
    }

    private void PickPack(string? folder)
    {
        if (SelectedProfile is null) return;
        var dlg = new OpenFileDialog
        {
            Title = "Hazır çeviri paketi seç",
            Filter = "Çeviri paketi (*.json;*.json.gz;*.gz)|*.json;*.json.gz;*.gz|Tüm dosyalar|*.*",
        };
        if (folder is not null) dlg.InitialDirectory = folder;
        if (dlg.ShowDialog(this) != true) return;
        SelectedProfile.PackPath = dlg.FileName;
        _c.SaveSettings();
        if (SelectedProfile.Id == _c.Settings.ActiveProfileId) PackInfo.Text = _c.LoadPack();
        else
        {
            var test = new PackLibrary();
            try { test.Load(dlg.FileName); PackInfo.Text = $"Geçerli paket: {test.Title} ({test.Count:N0} satır). Profili kullanınca yüklenir."; }
            catch (Exception ex) { PackInfo.Text = "Paket okunamadı: " + ex.Message; }
        }
        ProfileEditor.DataContext = null;
        ProfileEditor.DataContext = SelectedProfile;
        RefreshSummary();
    }

    private void RemovePack_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is null) return;
        SelectedProfile.PackPath = null;
        _c.SaveSettings();
        if (SelectedProfile.Id == _c.Settings.ActiveProfileId) _c.LoadPack();
        ProfileEditor.DataContext = null;
        ProfileEditor.DataContext = SelectedProfile;
        PackInfo.Text = "";
        RefreshSummary();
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
}
