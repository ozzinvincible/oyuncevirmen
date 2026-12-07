using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OyunCevirmen.App.Native;
using OyunCevirmen.App.Services;
using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Translation;

namespace OyunCevirmen.App.UI;

/// <summary>
/// İlk açılış kurulum sihirbazı: hoş geldin → ana motor (ekran kartındaki yerel model) → yedek motor (Ollama)
/// → kısayollar → özet. Sonunda motorları "ana: yerel, yedek: Ollama" düzenine getirir. İndirmeler arka planda sürer;
/// kullanıcı beklerken sonraki adımlara geçebilir.
/// </summary>
public partial class SetupWizard : Window
{
    private static readonly string[] StepTitles = ["Hoş geldin", "Ana çeviri motoru", "Yedek motor (Ollama)", "Kısayollar", "Hazır"];

    private readonly AppController _c;
    private readonly StackPanel[] _pages;
    private int _page;
    private bool _finished;
    private bool _mainBusy, _backupBusy;
    private bool _backupReady;
    private readonly string _ollamaModel;

    public SetupWizard(AppController controller)
    {
        _c = controller;
        InitializeComponent();
        _pages = [PageWelcome, PageMain, PageBackup, PageKeys, PageDone];
        _ollamaModel = OllamaSetup.TargetModel(_c.Settings.OllamaModel);
        BackupModelText.Text = $"•  Senin ekran kartına önerdiğim model: {_ollamaModel} ({OllamaSetup.ModelSizeText(_ollamaModel)} indirme). Kart belleğine göre seçtim; daha büyüğü oyun sırasında kartı zorlar.";
        BuildKeyList();
        Closing += (_, _) =>
        {
            if (_finished || NoSave) return;
            // Pencere kapatıldıysa sihirbaz bir daha kendiliğinden açılmaz (Hakkında'dan açılabilir); motorlara dokunulmaz.
            _c.Settings.SetupWizardDone = true;
            _c.SaveSettings();
        };
        ShowPage(0);
    }

    // ===================== Gezinme =====================

    /// <summary>Ekran görüntüsü aracı için: kapanırken ayar kaydetmez.</summary>
    internal bool NoSave { get; init; }

    internal void ShowPage(int index)
    {
        _page = Math.Clamp(index, 0, _pages.Length - 1);
        for (int i = 0; i < _pages.Length; i++) _pages[i].Visibility = i == _page ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = _page == 0 ? Visibility.Hidden : Visibility.Visible;
        SkipButton.Visibility = _page is 1 or 2 ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = _page == 0 ? "Başlayalım" : _page == _pages.Length - 1 ? "Uygulamayı kullanmaya başla" : "İleri";
        BuildStepList();
        if (_page == 1) RefreshMain();
        if (_page == 2) _ = RefreshBackupAsync();
        if (_page == 4) BuildSummary();
    }

    private void BuildStepList()
    {
        StepList.Children.Clear();
        for (int i = 0; i < StepTitles.Length; i++)
        {
            bool current = i == _page, done = i < _page;
            var badge = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(current ? Color.FromRgb(0x2F, 0xD3, 0xA8) : done ? Color.FromArgb(0x40, 0x2F, 0xD3, 0xA8) : Color.FromArgb(0x14, 255, 255, 255)),
                Child = new TextBlock
                {
                    Text = done ? "✓" : (i + 1).ToString(), FontSize = 12, FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = current ? new SolidColorBrush(Color.FromRgb(0x07, 0x0B, 0x17)) : Brushes.White,
                },
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            row.Children.Add(badge);
            row.Children.Add(new TextBlock
            {
                Text = StepTitles[i], Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 13.5,
                FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal, Opacity = current ? 1 : done ? 0.75 : 0.5,
            });
            StepList.Children.Add(row);
        }
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_page == _pages.Length - 1) Finish();
        else ShowPage(_page + 1);
    }

    private void Back_Click(object sender, RoutedEventArgs e) => ShowPage(_page - 1);

    private void Skip_Click(object sender, RoutedEventArgs e) => ShowPage(_page + 1);

    private void Instagram_Click(object sender, MouseButtonEventArgs e) => Feedback.OpenInstagram();

    // ===================== Ana motor =====================

    private void RefreshMain()
    {
        bool present = Translation.MarianTranslator.ModelsPresent();
        var gpu = GpuAdapters.Best();
        var card = gpu is null ? "Uygun ekran kartı bulunamadı; model yine de çalışmayı dener." : $"Kullanılacak kart: {gpu.Name} ({gpu.DedicatedMemory / 1073741824.0:0} GB).";
        if (!_mainBusy)
        {
            MainStatus.Text = present ? "✓ Model indirilmiş ve hazır" : "Model henüz indirilmemiş";
            MainDetail.Text = present ? card + " İstersen bir deneme çevirisi yap." : card + " 'Modeli indir'e bas; indirme sürerken sonraki adıma geçebilirsin.";
        }
        MainDownload.Visibility = present ? Visibility.Collapsed : Visibility.Visible;
        MainDownload.IsEnabled = !_mainBusy;
        MainTest.Visibility = present ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void MainDownload_Click(object sender, RoutedEventArgs e)
    {
        if (_mainBusy) return;
        _mainBusy = true;
        MainDownload.IsEnabled = false;
        MainProgress.Visibility = Visibility.Visible;
        MainStatus.Text = "İndiriliyor…";
        try
        {
            await Translation.MarianTranslator.DownloadAsync(new Progress<(string Text, double Fraction)>(p =>
            {
                MainDetail.Text = p.Text;
                MainProgress.Value = p.Fraction;
            }), CancellationToken.None);
            MainStatus.Text = "✓ İndirildi. Ekran kartına yükleniyor…";
            await _c.Local.WarmUpAsync();
            Log.Info("Kurulum sihirbazı: yerel çeviri modeli indirildi.");
            _mainBusy = false;
            RefreshMain();
        }
        catch (Exception ex)
        {
            _mainBusy = false;
            MainStatus.Text = "İndirme tamamlanamadı";
            MainDetail.Text = ex.Message + " Tekrar basınca kaldığı dosyadan sürer.";
            MainDownload.IsEnabled = true;
        }
        finally
        {
            MainProgress.Visibility = Visibility.Collapsed;
            if (_page == 4) BuildSummary();
        }
    }

    private async void MainTest_Click(object sender, RoutedEventArgs e)
    {
        MainTest.IsEnabled = false;
        MainDetail.Text = _c.Local.IsLoaded ? "Çevriliyor…" : "Model ekran kartına yükleniyor (ilk seferde birkaç saniye)…";
        try
        {
            await _c.Local.WarmUpAsync();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var r = await _c.Local.TranslateAsync(["Stay close to me and don't make a sound until we are past the guards."], TranslationContext.Default, CancellationToken.None);
            MainDetail.Text = $"“Stay close to me and don't make a sound until we are past the guards.”\n→ “{r[0]}”  ({sw.ElapsedMilliseconds} ms)";
        }
        catch (Exception ex) { MainDetail.Text = "Deneme başarısız: " + ex.Message; }
        finally { MainTest.IsEnabled = true; }
    }

    // ===================== Yedek motor =====================

    private async Task RefreshBackupAsync()
    {
        if (_backupBusy) return;
        BackupStatus.Text = "Durum denetleniyor…";
        var (next, text) = await OllamaSetup.StatusAsync(_c.Ollama, _ollamaModel, CancellationToken.None);
        if (_backupBusy) return;
        _backupReady = next == OllamaSetup.Step.Done;
        BackupStatus.Text = _backupReady ? "✓ Ollama hazır" : next switch
        {
            OllamaSetup.Step.Install => "Ollama henüz kurulu değil",
            OllamaSetup.Step.Start => "Ollama kurulu ama çalışmıyor",
            _ => "Ollama çalışıyor, çeviri modeli eksik",
        };
        BackupDetail.Text = text;
        BackupSetup.Content = _backupReady ? "Hazır ✓" : next == OllamaSetup.Step.Install ? "Tek tıkla kur ve hazırla" : "Kurulumu tamamla";
        BackupSetup.IsEnabled = !_backupReady;
    }

    private async void BackupSetup_Click(object sender, RoutedEventArgs e)
    {
        if (_backupBusy) return;
        _backupBusy = true;
        BackupSetup.IsEnabled = false;
        BackupProgress.Visibility = Visibility.Visible;
        BackupProgress.IsIndeterminate = true;
        BackupStatus.Text = "Hazırlanıyor… (sürerken sonraki adıma geçebilirsin)";
        try
        {
            var model = await OllamaSetup.RunAsync(_c.Ollama, _ollamaModel, new Progress<(string Text, double Fraction)>(p =>
            {
                BackupDetail.Text = p.Text;
                BackupProgress.IsIndeterminate = p.Fraction < 0;
                if (p.Fraction >= 0) BackupProgress.Value = p.Fraction;
            }), CancellationToken.None);
            _c.Settings.OllamaModel = model;
            _c.SaveSettings();
            _backupReady = true;
            BackupStatus.Text = "✓ Ollama hazır";
            BackupDetail.Text = $"Model: {model}. Ana motor bir sorun yaşarsa çeviriyi bu üstlenecek.";
            BackupSetup.Content = "Hazır ✓";
            Log.Info($"Kurulum sihirbazı: Ollama hazır ({model}).");
            if (_finished) ApplyEngines();
        }
        catch (Exception ex)
        {
            BackupStatus.Text = "Kurulum tamamlanamadı";
            BackupDetail.Text = ex.Message + " Tekrar basınca kaldığı yerden sürer.";
            BackupSetup.IsEnabled = true;
            if (_finished)
            {
                // Sihirbaz bitmişti ve Ollama'ya güvenilmişti: yedek çalışmayacağı için ücretsiz internet çevirisine dön.
                _c.Settings.FastEngine = EngineKind.MyMemory;
                _c.SaveSettings();
            }
        }
        finally
        {
            _backupBusy = false;
            BackupProgress.Visibility = Visibility.Collapsed;
            if (_page == 4) BuildSummary();
        }
    }

    // ===================== Kısayollar ve özet =====================

    private void BuildKeyList()
    {
        var s = _c.Settings;
        (string Key, string What)[] rows =
        [
            (s.HotkeySelectRegion, "Altyazı alanını seç: fareyle altyazının çıktığı bölgeyi çiz."),
            (s.HotkeyLive, "Canlı altyazı aç / kapat: seçili alandaki altyazılar geldikçe çevrilir."),
            (s.HotkeyScreen, "Ekranı bir kez çevir: o anda ekrandaki bütün yazılar."),
            (s.HotkeyLiveScreen, "Sürekli tam ekran: menü, envanter, görev ekranı değiştikçe çevirir."),
            (s.HotkeyToggleOverlay, "Çevirileri gizle / göster."),
            ($"{s.HotkeySubtitleBigger} / {s.HotkeySubtitleSmaller}", "Altyazıyı büyüt / küçült (canlı altyazı açıkken)."),
            ($"{s.HotkeySubtitleUp} / {s.HotkeySubtitleDown}", "Altyazıyı yukarı / aşağı taşı (canlı altyazı açıkken)."),
        ];
        foreach (var (key, what) in rows)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var badge = new Border
            {
                MinWidth = 150, Padding = new Thickness(10, 4, 10, 4), CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 14, 0),
                Background = new SolidColorBrush(Color.FromArgb(0x1A, 255, 255, 255)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)),
                BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = key, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12.5 },
            };
            DockPanel.SetDock(badge, Dock.Left);
            row.Children.Add(badge);
            row.Children.Add(new TextBlock { Text = what, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.88 });
            KeyList.Children.Add(row);
        }
    }

    private void BuildSummary()
    {
        Summary.Children.Clear();
        void Line(string mark, string title, string detail)
        {
            var t = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3), FontSize = 13.5 };
            t.Inlines.Add(new System.Windows.Documents.Run(mark + "  ") { Foreground = new SolidColorBrush(Color.FromRgb(0x2F, 0xD3, 0xA8)) });
            t.Inlines.Add(new System.Windows.Documents.Run(title) { FontWeight = FontWeights.SemiBold });
            t.Inlines.Add(new System.Windows.Documents.Run("  " + detail) { Foreground = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)) });
            Summary.Children.Add(t);
        }
        bool mainReady = Translation.MarianTranslator.ModelsPresent();
        Line(mainReady ? "✓" : "○", "Ana motor: yerel çeviri (ekran kartı)",
            mainReady ? "hazır." : _mainBusy ? "indiriliyor; bitince kendiliğinden kullanılacak." : "indirilmedi. Çeviri sekmesinden istediğin zaman indirebilirsin.");
        Line(_backupReady ? "✓" : "○", "Yedek motor: " + (_backupReady || _backupBusy ? $"Ollama ({_ollamaModel})" : "ücretsiz internet çevirisi (MyMemory)"),
            _backupReady ? "hazır." : _backupBusy ? "kuruluyor; bitince yedek olarak kullanılacak." : "Ollama'yı daha sonra Çeviri sekmesinden kurabilirsin.");
        Line("✓", "Kısayollar", $"{_c.Settings.HotkeySelectRegion}: alan seç, {_c.Settings.HotkeyLive}: canlı altyazı, {_c.Settings.HotkeyScreen}: ekranı çevir.");
    }

    // ===================== Bitiş =====================

    private void Finish()
    {
        _finished = true;
        ApplyEngines();
        _c.Settings.SetupWizardDone = true;
        _c.SaveSettings();
        Log.Info("Kurulum sihirbazı tamamlandı.");
        if (Translation.MarianTranslator.ModelsPresent()) _ = _c.Local.WarmUpAsync();
        DialogResult = true;
    }

    /// <summary>Ana: yerel model. Yedek: Ollama hazırsa (ya da kuruluyorsa) Ollama, değilse ücretsiz MyMemory. Melez mod kapalı.</summary>
    private void ApplyEngines()
    {
        _c.Settings.MainEngine = EngineKind.LocalGpu;
        _c.Settings.FastEngine = _backupReady || _backupBusy ? EngineKind.Ollama : EngineKind.MyMemory;
        _c.Settings.HybridEnabled = false;
        _c.SaveSettings();
    }
}
