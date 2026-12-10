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
/// İlk açılış kurulum sihirbazı: hoş geldin → çeviri motoru (bilgisayardaki yerel model) → nerede oynuyorsun?
/// → (PS5 ise) bağlantı yolu: uygulama içi chiaki-ng (hesap + eşleştirme + motor) ya da Sony PS Remote Play
/// → kısayollar → özet. Adımlar seçimlere göre değişir.
/// Sonunda motorları "ana: yerel, yedek: ücretsiz internet çevirisi" düzenine getirir. İndirme arka planda sürer;
/// kullanıcı beklerken sonraki adımlara geçebilir.
/// </summary>
public partial class SetupWizard : Window
{
    private static readonly string[] PageTitles =
        ["Hoş geldin", "Çeviri motoru", "Nerede oynuyorsun?", "Bağlantı yolu", "Hesap ve eşleştirme", "Görüntü motoru", "PS Remote Play", "Kısayollar", "Hazır"];
    private const int WherePage = 2, MethodPage = 3, PairPage = 4, EnginePage = 5, SonyPage = 6, KeysPage = 7;

    /// <summary>"Nerede oynuyorsun?" cevabı: null (henüz seçilmedi), false PC, true PS5.</summary>
    private bool? _ps5;
    /// <summary>PS5 bağlantı yolu seçildi mi (seçilmediyse bağlantı yolu sayfasından ileri gidilmez).</summary>
    private bool _methodChosen;

    private readonly AppController _c;
    private readonly StackPanel[] _pages;
    private int _page;
    private bool _finished;
    private bool _mainBusy;

    public SetupWizard(AppController controller)
    {
        _c = controller;
        InitializeComponent();
        _pages = [PageWelcome, PageMain, PageWhere, PageMethod, PagePair, PageEngine, PageSony, PageKeys, PageDone];
        if (_c.Settings.RemotePlay.IsPaired)
        {
            _ps5 = true;
            _methodChosen = true;
            _c.Settings.RemotePlay.Client = Ps5Client.BuiltIn;
        }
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

    /// <summary>Seçimlere göre gösterilecek sayfalar (sırayla).</summary>
    private List<int> Sequence()
    {
        var seq = new List<int> { 0, 1, WherePage };
        if (_ps5 == true)
        {
            seq.Add(MethodPage);
            if (_methodChosen)
            {
                if (_c.Settings.RemotePlay.Client == Ps5Client.SonyApp) seq.Add(SonyPage);
                else
                {
                    seq.Add(PairPage);
                    // Görüntü uygulamanın içine geliyorsa (DLL) motor indirme adımı yoktur.
                    if (!RemotePlayService.InAppVideo) seq.Add(EnginePage);
                }
            }
        }
        seq.Add(KeysPage);
        seq.Add(_pages.Length - 1);
        return seq;
    }

    internal void ShowPage(int index)
    {
        _page = Math.Clamp(index, 0, _pages.Length - 1);
        for (int i = 0; i < _pages.Length; i++) _pages[i].Visibility = i == _page ? Visibility.Visible : Visibility.Collapsed;
        var seq = Sequence();
        int pos = seq.IndexOf(_page);
        // Sayfanın üstündeki "ADIM 3 / 7 — ..." satırı (her sayfanın ilk yazısı).
        if (_pages[_page].Children[0] is TextBlock label)
        {
            var tag = _pages[_page].Tag as string;
            label.Text = $"ADIM {pos + 1} / {seq.Count}" + (string.IsNullOrEmpty(tag) ? "" : " — " + tag);
        }
        BackButton.Visibility = _page == 0 ? Visibility.Hidden : Visibility.Visible;
        SkipButton.Visibility = _page == 1 ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = _page == 0 ? "Başlayalım" : _page == _pages.Length - 1 ? "Uygulamayı kullanmaya başla" : "İleri";
        NextButton.IsEnabled = !(_page == WherePage && _ps5 is null) && !(_page == MethodPage && !_methodChosen);
        BuildStepList(seq);
        if (_page == 1) RefreshMain();
        if (_page == WherePage || _page == MethodPage) RefreshChoices();
        if (_page == PairPage) RefreshPs5();
        if (_page == EnginePage) RefreshEngine();
        if (_page == SonyPage) RefreshSony();
        if (_page == _pages.Length - 1) BuildSummary();
    }

    private void BuildStepList(List<int> seq)
    {
        StepList.Children.Clear();
        int curPos = seq.IndexOf(_page);
        for (int n = 0; n < seq.Count; n++)
        {
            int i = seq[n];
            bool current = i == _page, done = n < curPos;
            var badge = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(current ? Color.FromRgb(0x2F, 0xD3, 0xA8) : done ? Color.FromArgb(0x40, 0x2F, 0xD3, 0xA8) : Color.FromArgb(0x14, 255, 255, 255)),
                Child = new TextBlock
                {
                    Text = done ? "✓" : (n + 1).ToString(), FontSize = 12, FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = current ? new SolidColorBrush(Color.FromRgb(0x07, 0x0B, 0x17)) : Brushes.White,
                },
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            row.Children.Add(badge);
            row.Children.Add(new TextBlock
            {
                Text = PageTitles[i], Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 13.5,
                FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal, Opacity = current ? 1 : done ? 0.75 : 0.5,
            });
            StepList.Children.Add(row);
        }
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_page == _pages.Length - 1) Finish();
        else Go(+1);
    }

    private void Go(int step)
    {
        var seq = Sequence();
        int pos = seq.IndexOf(_page);
        ShowPage(seq[Math.Clamp(pos + step, 0, seq.Count - 1)]);
    }

    private void Back_Click(object sender, RoutedEventArgs e) => Go(-1);

    private void Skip_Click(object sender, RoutedEventArgs e) => Go(+1);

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
            if (_page == _pages.Length - 1) BuildSummary();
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

    // ===================== PS5 eşleştirme =====================

    private bool _ps5Hooked;
    private static readonly Brush ChosenBorder = new SolidColorBrush(Color.FromRgb(0x2F, 0xD3, 0xA8));

    private void ChoosePs5_Click(object sender, RoutedEventArgs e)
    {
        _ps5 = true;
        Go(+1);
    }

    private void ChoosePc_Click(object sender, RoutedEventArgs e)
    {
        _ps5 = false;
        // PC'de oynanıyor: bu bilgisayarın ekranı okunur.
        _c.Settings.Source = CaptureSourceKind.Screen;
        _c.SaveSettings();
        Go(+1);
    }

    private void ChooseBuiltIn_Click(object sender, RoutedEventArgs e)
    {
        _methodChosen = true;
        _c.Settings.RemotePlay.Client = Ps5Client.BuiltIn;
        // Uygulama içi görüntü dublajla çalışmaz (dublaj tarayıcıya bir pencere ister): bu yolu seçen doğrudan görüntü alsın.
        if (RemotePlayService.InAppVideo) _c.Settings.RemotePlay.Dubbing = false;
        _c.SaveSettings();
        Go(+1);
        // Hesap zaten bağlıysa ve konsol eşleşmemişse PS5'i hemen ağda ara.
        if (_c.RemotePlay.HasAccount && !_c.Settings.RemotePlay.IsPaired && Ps5Console.Text.Trim().Length == 0)
            _ = SearchPs5Async(quiet: true);
    }

    private void ChooseSony_Click(object sender, RoutedEventArgs e)
    {
        _methodChosen = true;
        _c.Settings.RemotePlay.Client = Ps5Client.SonyApp;
        _c.SaveSettings();
        Go(+1);
    }

    /// <summary>Ekran görüntüsü aracı için: verilen seçimlerle bir sayfayı gösterir.</summary>
    internal void PreviewChoice(bool? ps5, Ps5Client? client, int page)
    {
        _ps5 = ps5;
        _methodChosen = client is not null;
        if (client is { } cl) _c.Settings.RemotePlay.Client = cl;
        ShowPage(page);
    }

    private void RefreshChoices()
    {
        void Mark(Button b, bool on)
        {
            b.BorderBrush = on ? ChosenBorder : null;
            b.BorderThickness = new Thickness(on ? 2 : 1);
        }
        Mark(ChoosePs5, _ps5 == true);
        Mark(ChoosePc, _ps5 == false);
        var client = _c.Settings.RemotePlay.Client;
        Mark(ChooseBuiltIn, _methodChosen && client == Ps5Client.BuiltIn);
        Mark(ChooseSony, _methodChosen && client == Ps5Client.SonyApp);
    }

    // ===================== chiaki-ng motoru =====================

    private bool _engineBusy;

    private void RefreshEngine()
    {
        var svc = _c.RemotePlay;
        bool ready = svc.EngineReady;
        if (!_engineBusy)
        {
            EngineStatus.Text = ready ? "✓ chiaki-ng motoru indirilmiş ve hazır" : "Motor henüz indirilmemiş";
            EngineDetail.Text = ready
                ? "Bir şey yapmana gerek yok. PS5'te başlat'a bastığında motor arka planda açılır, penceresi görünmez."
                : "Şimdi indirmek için düğmeye bas (yalnız bir kez, ~120 MB). İndirme sürerken İleri'ye basıp devam edebilirsin; indirmezsen ilk 'PS5'te başlat'ta iner.";
        }
        EngineDownload.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
        EngineDownload.IsEnabled = !_engineBusy;
        if (_engineBusy && svc.Progress >= 0)
        {
            EngineProgress.Visibility = Visibility.Visible;
            EngineProgress.Value = svc.Progress;
            EngineDetail.Text = svc.Status;
        }
    }

    private async void EngineDownload_Click(object sender, RoutedEventArgs e)
    {
        if (_engineBusy) return;
        _engineBusy = true;
        EngineStatus.Text = "İndiriliyor…";
        HookRemotePlay();
        RefreshEngine();
        try
        {
            await _c.RemotePlay.EnsureEngineAsync(CancellationToken.None);
            Log.Info("Kurulum sihirbazı: chiaki-ng motoru indirildi.");
            _engineBusy = false;
        }
        catch (Exception ex)
        {
            _engineBusy = false;
            Log.Error("chiaki-ng indirme (sihirbaz)", ex);
            EngineStatus.Text = "İndirme tamamlanamadı";
            EngineDetail.Text = ex.Message + " Tekrar deneyebilir ya da sonra PS5'te başlat'a basarak indirebilirsin.";
            EngineProgress.Visibility = Visibility.Collapsed;
            EngineDownload.IsEnabled = true;
            return;
        }
        EngineProgress.Visibility = Visibility.Collapsed;
        if (_page == EnginePage) RefreshEngine();
        if (_page == _pages.Length - 1) BuildSummary();
    }

    // ===================== Sony PS Remote Play =====================

    private void RefreshSony()
    {
        var exe = SonyRemotePlay.ExePath();
        SonyInstallText.Text = exe is not null
            ? "✓ PS Remote Play bu bilgisayarda kurulu."
            : "Sony'nin sayfasından Windows sürümünü indir ve kur (ücretsiz). Kurduktan sonra 'Yeniden denetle'ye bas.";
        SonyDownload.Visibility = exe is null ? Visibility.Visible : Visibility.Collapsed;
        SonyOpen.IsEnabled = exe is not null;
        var w = SonyRemotePlay.FindWindow();
        if (_c.Settings.Source == CaptureSourceKind.Window && _c.Settings.WindowTitle is { Length: > 0 } t && w is not null)
            SonyStatus.Text = $"✓ Okunacak pencere: {t}";
        NextButton.Content = "İleri";
    }

    private void SonyDownload_Click(object sender, RoutedEventArgs e) => SonyRemotePlay.OpenDownloadPage();

    private void SonyRecheck_Click(object sender, RoutedEventArgs e) => RefreshSony();

    private void SonyOpen_Click(object sender, RoutedEventArgs e)
    {
        SonyStatus.Text = SonyRemotePlay.Launch()
            ? "PS Remote Play açılıyor. Oturum açıp PS5'e bağlan, görüntü gelince 'Pencereyi bul'a bas."
            : "PS Remote Play bulunamadı; önce kur.";
    }

    private void SonyFind_Click(object sender, RoutedEventArgs e)
    {
        var w = SonyRemotePlay.FindWindow();
        if (w is null)
        {
            SonyStatus.Text = "PS Remote Play penceresi bulunamadı. Uygulama açık ve PS5'e bağlı mı? Pencereyi simge durumuna küçültme.";
            return;
        }
        _c.Settings.Source = CaptureSourceKind.Window;
        _c.Settings.WindowTitle = w.Title;
        _c.SaveSettings();
        Log.Info($"Kurulum sihirbazı: PS Remote Play penceresi seçildi ({w.Title}).");
        SonyStatus.Text = $"✓ Okunacak pencere: {w.Title}. Altyazılar bu pencereden okunacak.";
    }

    private void HookRemotePlay()
    {
        if (_ps5Hooked) return;
        _ps5Hooked = true;
        void OnChanged() => Dispatcher.InvokeAsync(() =>
        {
            if (_page == PairPage) RefreshPs5();
            if (_page == EnginePage) RefreshEngine();
        });
        _c.RemotePlay.Changed += OnChanged;
        Closed += (_, _) => _c.RemotePlay.Changed -= OnChanged;
    }

    private void RefreshPs5()
    {
        if (!_ps5Hooked && _c.Settings.RemotePlay.Host.Length > 0 && Ps5Console.Text.Length == 0) Ps5Console.Text = _c.Settings.RemotePlay.Host;
        HookRemotePlay();
        var svc = _c.RemotePlay;
        var rp = _c.Settings.RemotePlay;
        bool account = svc.HasAccount;
        Ps5AccountText.Text = account
            ? $"✓ Giriş yapıldı: {(rp.OnlineId.Length > 0 ? rp.OnlineId : "PlayStation hesabı")}. Yanlış hesapsa yeniden giriş yapabilirsin."
            : "PS5'e eklediğin İKİNCİ hesapla giriş yap. Şifren yalnız Sony'nin kendi sitesine (sony.com) gider, uygulamaya gelmez.";
        Ps5LoginButton.Content = account ? "Başka hesapla giriş" : "Sony hesabıyla giriş yap";
        Ps5PairText.Text = rp.IsPaired
            ? $"✓ Eşleştirildi: {(rp.Nickname.Length > 0 ? rp.Nickname : "PS5")} ({rp.Host}). İleri'ye basabilirsin."
            : "PS5'te ikinci hesapla oturum aç: Ayarlar › Sistem › Uzaktan Oynatma › Aygıtı Eşle. Ekrandaki 8 haneli kodu buraya yaz ve Eşleştir'e bas (kod ekranı açık kalsın).";
        Ps5PairButton.IsEnabled = account && !svc.Busy;
        Ps5SearchButton.IsEnabled = !svc.Busy;
        Ps5Status.Text = svc.Status;
        if (svc.StatusIsError) Ps5Status.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x7A));
        else Ps5Status.ClearValue(TextBlock.ForegroundProperty);
        NextButton.Content = !rp.IsPaired ? "Sonra eşleştiririm, ileri" : "İleri";
    }

    private void Ps5Login_Click(object sender, RoutedEventArgs e)
    {
        var w = new PsnLoginWindow { Owner = this };
        if (w.ShowDialog() == true && w.Account is { } account)
        {
            _c.RemotePlay.SetAccount(account);
            // Aynı oturum anahtarı PS5'te açık oyunu tanımak için de kullanılır (ikinci giriş istenmez).
            if (_c.Presence.Connect(account))
            {
                _c.Games?.CheckPs5Soon();
                PsnSuccessDialog.Show(this, account.OnlineId);
            }
            Log.Info("Kurulum sihirbazı: PlayStation hesabı bağlandı.");
            if (!_c.Settings.RemotePlay.IsPaired) _ = SearchPs5Async(quiet: true);
        }
        else if (w.Error is { } err) _c.RemotePlay.ReportError(err);
        RefreshPs5();
    }

    private async void Ps5Search_Click(object sender, RoutedEventArgs e) => await SearchPs5Async(quiet: false);

    private async Task SearchPs5Async(bool quiet)
    {
        _c.RemotePlay.ReportStatus("Ağda PS5 aranıyor…");
        try
        {
            var typed = Ps5Console.Text.Trim();
            var found = await OyunCevirmen.Core.RemotePlay.Ps5Discovery.SearchAsync(TimeSpan.FromSeconds(2.5), typed.Length > 0 ? typed : null);
            var ps5 = found.Where(x => x.IsPs5).ToList();
            Ps5Console.Items.Clear();
            foreach (var x in ps5) Ps5Console.Items.Add(x.Address);
            if (ps5.Count == 0)
            {
                if (!quiet) _c.RemotePlay.ReportError("Ağda PS5 bulunamadı. PS5 açık ve bu bilgisayarla aynı ağda mı? Bulunamıyorsa PS5'in IP adresini kutuya yaz (PS5: Ayarlar › Ağ › Bağlantı Durumu).");
                else _c.RemotePlay.ReportStatus("");
                return;
            }
            Ps5Console.Text = ps5[0].Address;
            _c.RemotePlay.ReportStatus(string.Join("  ·  ", ps5.Select(x => $"Bulundu: {x.Name} ({x.Address}, {(x.Awake ? "açık" : "dinlenme modunda")})")));
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or InvalidOperationException)
        {
            _c.RemotePlay.ReportError("PS5 aranamadı: " + ex.Message);
        }
    }

    private async void Ps5Pair_Click(object sender, RoutedEventArgs e)
    {
        var pin = new string(Ps5Pin.Text.Where(char.IsDigit).ToArray());
        if (pin.Length != 8)
        {
            _c.RemotePlay.ReportError("PS5 ekranındaki 8 haneli kodu yaz.");
            return;
        }
        var host = Ps5Console.Text.Trim();
        if (host.Length == 0)
        {
            await SearchPs5Async(quiet: false);
            host = Ps5Console.Text.Trim();
            if (host.Length == 0) return;
        }
        try
        {
            var result = await _c.RemotePlay.PairAsync(host, pin, CancellationToken.None);
            Ps5Pin.Text = "";
            Log.Info($"Kurulum sihirbazı: PS5 eşleştirildi ({result.Nickname}).");
        }
        catch (OyunCevirmen.Core.RemotePlay.RemotePlayException ex) { _c.RemotePlay.ReportError(ex.Message); }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or System.IO.IOException or FormatException)
        {
            Log.Error("PS5 eşleştirme (sihirbaz)", ex);
            _c.RemotePlay.ReportError("Eşleştirme başarısız: " + ex.Message);
        }
        RefreshPs5();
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
            mainReady ? "hazır." : _mainBusy ? "indiriliyor; bitince kendiliğinden kullanılacak." : "indirilmedi. Ayarlar › Çeviri'den istediğin zaman indirebilirsin.");
        bool paddleReady = OyunCevirmen.App.Ocr.PaddleOcr.ModelsPresent();
        Line(paddleReady ? "✓" : "○", "Yazı okuyucu: PaddleOCR (ekran kartı)",
            paddleReady ? "hazır. Oyun ve PS5 yazılarını Windows OCR'dan çok daha iyi okur; çalışamazsa Windows OCR yedek olarak devreye girer."
                        : "indiriliyor (~15 MB); inene kadar Windows OCR okur, sonra kendiliğinden geçilir.");
        var rpSet = _c.Settings.RemotePlay;
        if (_ps5 != true)
            Line("✓", "Oynadığın yer: PC", "bu bilgisayarın ekranı okunur. Ana Sayfa › PC'de başlat ya da " + _c.Settings.HotkeyLive + ".");
        else if (rpSet.Client == Ps5Client.SonyApp)
        {
            bool installed = SonyRemotePlay.Installed;
            Line(installed ? "✓" : "○", "PS5: Sony PS Remote Play",
                installed ? "kurulu. Ana Sayfa › PS5'te başlat: PS Remote Play açılır, PS5'e bağlanınca penceresi okunup çeviri başlar."
                          : "henüz kurulmadı. Kurduktan sonra Ana Sayfa › PS5'te başlat'a basman yeter.");
        }
        else
        {
            Line(rpSet.IsPaired ? "✓" : "○", "PS5: doğrudan uygulamanın içinden",
                rpSet.IsPaired ? $"eşleştirildi ({(rpSet.Nickname.Length > 0 ? rpSet.Nickname : rpSet.Host)}). Ana Sayfa › PS5'te başlat: görüntü gelir, çeviri kendiliğinden açılır."
                : _c.RemotePlay.HasAccount ? "hesap bağlı, konsol henüz eşleşmedi. PS5 ve Telefon sekmesinden tamamlayabilirsin."
                : "bağlanmadı. PS5 ve Telefon sekmesinden istediğin zaman eşleştirebilirsin.");
            bool engine = RemotePlayService.InAppVideo || _c.RemotePlay.EngineReady;
            if (!RemotePlayService.InAppVideo) Line(engine ? "✓" : "○", "Görüntü motoru (chiaki-ng)", engine ? "hazır." : _engineBusy ? "indiriliyor." : "ilk 'PS5'te başlat'ta indirilecek (~120 MB).");
        }
        Line("✓", "Yedek: ücretsiz internet çevirisi", "yerel model hazır olana kadar ya da bir sorun yaşarsa kullanılır.");
        Line("✓", "Kısayollar", $"{_c.Settings.HotkeySelectRegion}: alan seç, {_c.Settings.HotkeyLive}: canlı altyazı, {_c.Settings.HotkeyScreen}: ekranı çevir.");
    }

    // ===================== Bitiş =====================

    private void Finish()
    {
        _finished = true;
        ApplyEngines();
        // PS5'i "doğrudan uygulamanın içinden" yoluyla bitiren (eşleşmiş olup bu yol kendiliğinden seçilen dahil)
        // "PS5'te başlat"a basınca görüntüyü uygulamanın içinde alsın: dublaj ayrı chiaki-ng penceresi açtırır.
        if (_ps5 == true && _c.Settings.RemotePlay.Client == Ps5Client.BuiltIn && RemotePlayService.InAppVideo && _c.Settings.RemotePlay.Dubbing)
        {
            _c.Settings.RemotePlay.Dubbing = false;
            Log.Info("Sihirbaz: uygulama içi PS5 görüntüsü seçildi, Türkçe dublaj kapatıldı (Ana Sayfa'dan yeniden açılabilir).");
        }
        _c.Settings.SetupWizardDone = true;
        _c.SaveSettings();
        Log.Info("Kurulum sihirbazı tamamlandı.");
        if (Translation.MarianTranslator.ModelsPresent()) _ = _c.Local.WarmUpAsync();
        DialogResult = true;
    }

    /// <summary>Ana: yerel model. Yedek: ücretsiz MyMemory. Melez mod kapalı.</summary>
    private void ApplyEngines()
    {
        _c.Settings.MainEngine = EngineKind.LocalGpu;
        _c.Settings.FastEngine = EngineKind.MyMemory;
        _c.Settings.HybridEnabled = false;
        _c.SaveSettings();
    }
}
