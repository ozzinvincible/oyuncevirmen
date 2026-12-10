using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using OyunCevirmen.App.Services;
using OyunCevirmen.Core.Help;
using OyunCevirmen.Core.Pipeline;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.UI;

/// <summary>Ana sayfa: üç başlatma düğmesi, Türkçe dublaj, durum kartları, canlı akış sayaçları ve güncelleme kartı.</summary>
public partial class MainWindow
{
    // Vurgu rengi temayı izler.
    private static Brush Teal => Application.Current?.TryFindResource("ThemeAccent") as Brush ?? Brushes.Teal;
    private static readonly SolidColorBrush Idle = Frozen(0x6B, 0x72, 0x80);
    private static readonly SolidColorBrush Amber = Frozen(0xF5, 0xB8, 0x3D);
    private static Brush BarOn => Teal;
    private static Brush BarOff => Application.Current?.TryFindResource("ThemeTrack") as Brush ?? Brushes.DimGray;
    private readonly Border[] _bars = new Border[LiveStats.BucketCount];
    private DispatcherTimer? _statsTimer;

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private void SetupHome()
    {
        _loading = true;
        HomeDubbing.IsChecked = _c.Settings.RemotePlay.Dubbing;
        _loading = false;

        for (int i = 0; i < _bars.Length; i++)
        {
            _bars[i] = new Border { CornerRadius = new CornerRadius(3), Margin = new Thickness(2, 0, 2, 0), VerticalAlignment = VerticalAlignment.Bottom, Height = 3, Background = BarOff };
            HomeBars.Children.Add(_bars[i]);
        }
        _c.StatsChanged += () => Dispatcher.InvokeAsync(RefreshStats);
        _c.Updater.Changed += () => Dispatcher.InvokeAsync(() =>
        {
            RefreshUpdateCard();
            // Ayarlardaki güncelleme satırı da kendiliğinden güncellensin.
            ApplyUpdate.IsEnabled = _c.Updater.UpdateReady;
            if (_c.Updater.UpdateReady) UpdateInfo.Text = $"Yeni sürüm hazır: {_c.Updater.PendingVersion}. Çeviri kullanılmadığında kendiliğinden kurulur.";
        });
        // Dilimler zamanla kaysın; yalnız ana sayfa açıkken.
        _statsTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _statsTimer.Tick += (_, _) => { if (Tabs.SelectedItem is TabItem { Tag: "ana" } && IsVisible) RefreshStats(); };
        _statsTimer.Start();

        RefreshUpdateCard();
        RefreshPcAudio();
        RefreshStats();
        RefreshHome();
    }

#if DEBUG
    /// <summary>Ekran görüntüsü için başlatma düğmelerini çalışıyormuş gibi gösterir ("pc", "full", "ps5").</summary>
    internal string? DebugStartState { get; set; }
    internal void DebugRefreshHome() => RefreshHome();
#endif

    /// <summary>Başlatma düğmeleri, durum kartları ve önizleme etiketi.</summary>
    private void RefreshHome()
    {
        if (_statsTimer is null) return; // ana sayfa henüz kurulmadı
        RefreshShowOn();
        var s = _c.Settings;
        var usedPack = string.IsNullOrWhiteSpace(s.ActiveProfile.PackPath) ? null
            : _c.AvailablePacks.FirstOrDefault(p => string.Equals(p.Path, s.ActiveProfile.PackPath, StringComparison.OrdinalIgnoreCase));
        HomePickText.Text = usedPack is not null ? "Kullanılan: " + usedPack.GameTitle
            : !string.IsNullOrWhiteSpace(s.ActiveProfile.PackPath) ? "Kullanılan: " + System.IO.Path.GetFileName(s.ActiveProfile.PackPath)
            : AppController.ManualIdentity(s.ActiveProfile) is { } manual ? $"Seçili oyun: {manual.Title} · satırlar havuza gidiyor"
            : "Oyunun için listeden yama seç ya da yeni oyun ekle";
        var rp = s.RemotePlay;
        var svc = _c.RemotePlay;
        bool ps5 = svc.Streaming;
        bool ps5Busy = !ps5 && _rpCts is not null;
        bool pc = _c.LiveRunning && !ps5 && !ps5Busy;
        bool full = _c.LiveScreenRunning;
#if DEBUG
        if (DebugStartState == "pc") pc = true;
        if (DebugStartState == "full") full = true;
        if (DebugStartState == "ps5") ps5 = true;
#endif

        RefreshHomeKeys();
        StartPs5Title.Text = ps5 ? "PS5'te çeviri başladı" : ps5Busy ? "Bağlanıyor…" : "PS5'te başlat";
        StartPs5Sub.Text = ps5 ? "Durdurmak için bas"
            : ps5Busy ? "Vazgeçmek için yeniden bas"
            : rp.Client == Ps5Client.SonyApp ? "Sony PS Remote Play ile bağlanır"
            : !rp.IsPaired ? "Önce PS5'i bir kez eşleştir"
            : rp.Dubbing ? "Remote Play + Türkçe dublaj"
            : "Remote Play ile bağlanır";
        StartPs5Badge.Visibility = ps5 ? Visibility.Visible : Visibility.Collapsed;
        LiveTitle.Text = pc ? "PC'de çeviri başladı" : "PC'de başlat";
        if (pc) StartPcSub.Text = $"Seçtiğin alan çevriliyor · durdurmak için bas ya da {s.HotkeyLive}";
        LiveScreenTitle.Text = full ? "PC'de tam ekran çeviri başladı" : "PC tam ekran";
        if (full) StartFullSub.Text = $"Bütün ekran çevriliyor · durdurmak için bas ya da {s.HotkeyLiveScreen}";

        // Çalışan çeviri varsa yalnız onun düğmesi kalır ve bütün satırı kaplar; renkli olan açık olandır.
        bool anyOn = ps5 || ps5Busy || pc || full;
        StartButtonState(StartPs5, StartPs5Sub, 0, ps5 || ps5Busy, anyOn);
        StartButtonState(StartPc, StartPcSub, 2, pc, anyOn);
        StartButtonState(StartFull, StartFullSub, 4, full, anyOn);

        // PS5 kartı
        CardPs5Value.Text = ps5 ? "Bağlı" : ps5Busy ? "Bağlanıyor" : rp.IsPaired ? "Eşleştirildi" : svc.HasAccount ? "Eşleştirilmedi" : "Kurulmadı";
        CardPs5Sub.Text = rp.IsPaired ? $"{(rp.Nickname.Length > 0 ? rp.Nickname : "PS5")} · {rp.Host}" : "Kurmak için dokun";
        CardPs5Dot.Fill = ps5 ? Teal : ps5Busy || rp.IsPaired ? Amber : Idle;

        // Kaynak kartı
        if (s.Source == CaptureSourceKind.Screen)
        {
            CardScreenValue.Text = $"Ekran {s.MonitorIndex + 1}";
            CardScreenSub.Text = "PC oyunu";
        }
        else
        {
            CardScreenValue.Text = ps5 ? "PS5 görüntüsü" : "Pencere";
            CardScreenSub.Text = ps5 ? "Remote Play" : s.WindowTitle;
        }
        // Oyun tanındıysa (program adından ya da altyazıdan) kartta oyunun adı görünür.
        var game = _c.Packs.LoadedPath is null ? "" : OyunCevirmen.Core.Translation.PackEntry.CleanTitle(_c.Packs.Title);
        if (game.Length > 0)
        {
            CardScreenSub.Text = CardScreenValue.Text + " · hazır yama";
            CardScreenValue.Text = game;
            CardScreen.ToolTip = $"Oyun: {game}. Hazır çeviri kullanılıyor; yerel çeviri yalnız yamada olmayan satırlarda.";
            if (_c.CurrentPackTag() is { } tag)
            {
                CardScreenGame.Background = new System.Windows.Media.ImageBrush(Overlay.GameIcons.For(tag)) { Stretch = System.Windows.Media.Stretch.UniformToFill };
                CardScreenGame.Visibility = Visibility.Visible;
            }
        }
        else
        {
            CardScreen.ToolTip = null;
            CardScreenGame.Visibility = Visibility.Collapsed;
        }

        HomeLiveDot.Fill = _c.LiveRunning || full ? Teal : Idle;
        RefreshHomeSub();
        RefreshHomeBubble();
    }

    /// <summary>
    /// Başlatma düğmesinin görünümü: açıksa PS5 düğmesinin renkli zemini ve tam genişlik; kapalıysa sade zemin.
    /// Başka bir çeviri açıkken kapalı düğmeler gizlenir.
    /// </summary>
    private static void StartButtonState(Button b, TextBlock sub, int column, bool on, bool anyOn)
    {
        if (on)
        {
            b.SetResourceReference(Control.BackgroundProperty, "ThemeHeroBrush");
            b.SetResourceReference(Control.BorderBrushProperty, "ThemeAccent55");
            b.Foreground = System.Windows.Media.Brushes.White;
            sub.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD8, 0xF5, 0xEE));
        }
        else
        {
            b.SetResourceReference(Control.BackgroundProperty, "ThemeSurface");
            b.SetResourceReference(Control.BorderBrushProperty, "ThemeBorder");
            b.ClearValue(Control.ForegroundProperty);
            sub.SetResourceReference(TextBlock.ForegroundProperty, "ThemeMuted");
        }
        b.Visibility = anyOn && !on ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetColumn(b, on ? 0 : column);
        Grid.SetColumnSpan(b, on ? 5 : 1);
    }

    /// <summary>Altyazı kartı: çeviri nerede görünüyor (oyunun üstünde ya da ayrı pencerede).</summary>
    private void RefreshHomeSub()
    {
        if (_statsTimer is null) return;
        var s = _c.Settings;
        var w = s.SubtitleWindow;
        if (w.Enabled)
        {
            var monitors = Capture.ScreenCapture.Monitors();
            int idx = -1;
            for (int i = 0; i < monitors.Count; i++)
            {
                var b = monitors[i].Bounds;
                if (w.X >= b.Left && w.X < b.Right && w.Y >= b.Top && w.Y < b.Bottom) { idx = i; break; }
            }
            CardSubValue.Text = "Ayrı pencere";
            CardSubSub.Text = (idx >= 0 && monitors.Count > 1 ? $"Ekran {idx + 1} · " : "") + $"{w.FontSize:0} pt" + (w.AlsoOnGame ? " · oyunda da" : "");
        }
        else
        {
            CardSubValue.Text = "Oyunun üstünde";
            CardSubSub.Text = $"{s.BarFontSize:0} pt · ayarlamak için dokun";
        }
    }

    private void CardSub_Click(object sender, RoutedEventArgs e) => SelectTab("gorunum");

    /// <summary>Kısayollar düğmelerin alt satırında ve ipuçlarında yazılır (dar pencerede başlıklar kesilmesin).</summary>
    private void RefreshHomeKeys()
    {
        var s = _c.Settings;
        if (!_c.LiveRunning) StartPcSub.Text = $"Seçtiğin alanı okur · {s.HotkeyLive}";
        if (!_c.LiveScreenRunning) StartFullSub.Text = $"Bütün ekranı okur · {s.HotkeyLiveScreen}";
        HomeBtnRegion.ToolTip = $"Okunacak alanı ekranda çiz (kısayol: {s.HotkeySelectRegion})";
        HomeBtnScreen.ToolTip = $"Ekranı bir kez çevir (kısayol: {s.HotkeyScreen})";
    }

    private bool? _homeNarrow;

    /// <summary>Dar pencerede sağ sütun (kartlar, sayaçlar) önizlemenin altına iner; böylece düğmeler sığar.</summary>
    private void HomeGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool narrow = e.NewSize.Width < 1080;
        // Geniş pencerede sağ sütun da genişler; kart yazıları ("Oyunun üstünde", "Yerel çeviri") kesilmesin.
        if (!narrow) HomeSideCol.Width = new GridLength(Math.Clamp(e.NewSize.Width * 0.31, 364, 480));
        if (narrow == _homeNarrow) return;
        _homeNarrow = narrow;
        Grid.SetRow(HomeSide, narrow ? 1 : 0);
        Grid.SetColumn(HomeSide, narrow ? 0 : 2);
        Grid.SetColumnSpan(HomeSide, narrow ? 3 : 1);
        HomeSide.Margin = new Thickness(0, narrow ? 18 : 0, 0, 0);
        HomeGapCol.Width = new GridLength(narrow ? 0 : 18);
        HomeSideCol.Width = new GridLength(narrow ? 0 : Math.Clamp(e.NewSize.Width * 0.31, 364, 480));
        HomeCards.Columns = narrow ? 4 : 2;
    }

    /// <summary>Önizlemenin üstündeki çeviri balonu: yalnız çeviri açıkken son Türkçe satır.</summary>
    private void RefreshHomeBubble()
    {
        ApplyHomePreviewHidden();
        bool show = !_c.Settings.HideHomePreview && (_c.LiveRunning || _c.LiveScreenRunning) && !string.IsNullOrWhiteSpace(_c.LastTranslation);
        HomeBubble.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) HomeBubbleText.Text = _c.LastTranslation;
    }

    /// <summary>"Önceki diyaloğu göster": altyazı penceresinde bir önceki çeviri de üstte soluk görünür.</summary>
    private void HomePrevLine_Click(object sender, RoutedEventArgs e)
    {
        var w = _c.Settings.SubtitleWindow;
        w.ShowPrevious = !w.ShowPrevious;
        _c.SaveSettings();
        _loading = true;
        try { SubWinPrevBox.IsChecked = w.ShowPrevious; }
        finally { _loading = false; }
        _c.SubtitleWin?.Update();
        RefreshSubtitlePreview();
        RefreshHomePrevLine();
        AddLog(w.ShowPrevious ? "Altyazı penceresinde bir önceki diyalog da gösterilecek." : "Altyazı penceresinde yalnız son diyalog gösterilecek.");
    }

    private void RefreshHomePrevLine()
    {
        bool on = _c.Settings.SubtitleWindow.ShowPrevious;
        HomePrevText.Text = on ? "Önceki diyalog: AÇIK" : "Önceki diyaloğu göster";
        if (on)
        {
            HomePrevLine.SetResourceReference(BorderBrushProperty, "ThemeAccent");
            HomePrevGlyph.SetResourceReference(TextBlock.ForegroundProperty, "ThemeAccentText");
        }
        else
        {
            HomePrevLine.SetResourceReference(BorderBrushProperty, "ThemeTint1A");
            HomePrevGlyph.ClearValue(TextBlock.ForegroundProperty);
        }
    }

    private void HomeHidePreview_Click(object sender, RoutedEventArgs e)
    {
        bool hide = !_c.Settings.HideHomePreview;
        _c.Settings.HideHomePreview = hide;
        _c.SaveSettings();
        UpdatePreviewActive();
        RefreshHomeBubble();
    }

    /// <summary>Görüntü gizliyse önizleme yerine son diyaloglar (en yenisi altta, kendiliğinden kayar).</summary>
    private void ApplyHomePreviewHidden()
    {
        RefreshHomePrevLine();
        bool hide = _c.Settings.HideHomePreview;
        HomePreview.Visibility = hide ? Visibility.Hidden : Visibility.Visible;
        HomeDialogs.Visibility = hide ? Visibility.Visible : Visibility.Collapsed;
        HomeHideText.Text = hide ? "Görüntüyü göster" : "Altyazıyı göster";
        HomeHideGlyph.Text = hide ? "\uE7B3" : "\uED1E";
        if (!hide) return;
        HomeWhere.Visibility = Visibility.Collapsed;
        HomeResBadge.Visibility = Visibility.Collapsed;
        HomeSourceText.Text = _c.LiveRunning || _c.LiveScreenRunning ? "DİYALOGLAR · ÇEVİRİ AÇIK" : "DİYALOGLAR · GÖRÜNTÜ GİZLİ";

        // Aynı satırın önce hızlı sonra iyileştirilmiş çevirisi geçmişe iki kez düşer: her İngilizce satırın en yenisi kalır.
        var lines = new List<Core.Server.HistoryLine>();
        var seen = new HashSet<string>();
        foreach (var h in _c.Hub.Snapshot().History)
            if (seen.Add(h.Source)) lines.Add(h);
        lines.Reverse();
        if (lines.Count > 25) lines = lines.Skip(lines.Count - 25).ToList();
        string key = string.Join("|", lines.Select(l => l.Translation));
        if (key == _homeDialogsKey) return;
        _homeDialogsKey = key;
        HomeDialogsEmpty.Visibility = lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        HomeDialogsList.Children.Clear();
        for (int i = 0; i < lines.Count; i++)
        {
            bool latest = i == lines.Count - 1;
            var item = new StackPanel { Margin = new Thickness(0, 0, 0, 14), Opacity = latest ? 1 : 0.72 };
            item.Children.Add(new TextBlock
            {
                Text = lines[i].Translation, TextWrapping = TextWrapping.Wrap, FontSize = latest ? 19 : 16,
                FontWeight = latest ? FontWeights.SemiBold : FontWeights.Normal, LineHeight = latest ? 26 : 22,
            });
            item.Children.Add(new TextBlock
            {
                Text = lines[i].Source, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 3, 0, 0),
                Foreground = (Brush)FindResource("ThemeMuted"),
            });
            HomeDialogsList.Children.Add(item);
        }
        HomeDialogsScroll.ScrollToEnd();
    }

    private string _homeDialogsKey = "\0";

    private void SetHomePreviewState(bool live, string title, string? source)
    {
        if (_c.Settings.HideHomePreview) { ApplyHomePreviewHidden(); return; }
        HomeSourceText.Text = live && (_c.LiveRunning || _c.LiveScreenRunning) ? "CANLI · ÇEVİRİ AÇIK" : title;
        HomeLiveDot.Fill = live ? Teal : Idle;
        // Görüntü yokken kocaman "Görüntü yok" yerine nerede oynandığı sorulur.
        // (Duraklatılmış önizlemede değil: orada son kare kalır.)
        bool empty = !live && title == "GÖRÜNTÜ YOK";
        HomeWhere.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        if (empty) HomeWhereText.Text = _c.Settings.RemotePlay.IsPaired
            ? "PS5 eşleştirildi: PS5'i seçersen hemen bağlanırız. PC için adım adım gösteririz."
            : "Seç, gerisini adım adım gösterelim.";
        if (source is { Length: > 0 })
        {
            HomeResText.Text = source;
            HomeResBadge.Visibility = Visibility.Visible;
        }
        else if (!live) HomeResBadge.Visibility = Visibility.Collapsed;
    }

    private void RefreshStats()
    {
        var snap = _c.Stats.Snapshot(DateTime.UtcNow);
        StatLines.Text = snap.LinesPerMinute.ToString();
        StatReady.Text = snap.LinesPerMinute == 0 ? "—" : $"%{snap.ReadyPercent}";
        StatAvg.Text = snap.AverageSeconds is { } avg ? (avg < 1 ? $"{avg * 1000:0} ms" : $"{avg:0.0} sn") : "—";
        if (_c.LiveTimingInfo?.Recent is { Count: > 0 } lat)
        {
            StatLatency.Text = $"İngilizce görünme: ~{lat.ExposedMs:0} ms  ·  Türkçe: ~{(lat.TurkishMs < 1000 ? $"{lat.TurkishMs:0} ms" : $"{lat.TurkishMs / 1000:0.0} sn")}";
            StatLatency.Visibility = Visibility.Visible;
        }
        else StatLatency.Visibility = Visibility.Collapsed;
        int max = Math.Max(1, snap.Buckets.Max());
        for (int i = 0; i < _bars.Length && i < snap.Buckets.Count; i++)
        {
            int n = snap.Buckets[i];
            _bars[i].Height = n == 0 ? 3 : 6 + 24.0 * n / max;
            _bars[i].Background = n == 0 ? BarOff : BarOn;
            _bars[i].Opacity = n == 0 ? 1 : 0.45 + 0.55 * n / max;
        }
    }

    private void RefreshUpdateCard()
    {
        var u = _c.Updater;
        if (!u.UpdateAnnounced)
        {
            UpdateCard.Visibility = Visibility.Collapsed;
            return;
        }
        bool ready = u.UpdateReady;
        bool downloading = !ready && u.UpdateFound;
        UpdateTitle.Text = downloading ? $"Güncelleme indiriliyor: {u.PendingVersion}" : $"Güncelleme var: {u.PendingVersion}";
        UpdateText.Text = ready
            ? "Kurmak için dokun. Dokunmazsan çeviri kapalıyken kendiliğinden kurulur; uygulama birkaç saniyede yeniden açılır, ayarların korunur."
            : downloading
                ? $"Arka planda indiriliyor (%{u.DownloadProgress ?? 0}). Bitince buradan kurabilirsin; çeviri kapalıysa kendiliğinden kurulur."
                : "Oyun sürerken indirilmez. Çeviri kapanınca arka planda indirilip kurulur; hemen kurmak istersen dokun.";
        UpdateProgress.Value = u.DownloadProgress ?? 100;
        UpdateProgress.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
        UpdateNowButton.IsEnabled = !downloading;
        UpdateNowButton.Content = ready ? "Şimdi güncelle" : downloading ? "İndiriliyor…" : "Şimdi indir ve kur";
        UpdateCard.Cursor = downloading ? null : System.Windows.Input.Cursors.Hand;
        string notes = u.PendingNotes;
        UpdateNotes.Text = notes;
        UpdateNotesButton.Visibility = notes.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateCard.Visibility = Visibility.Visible;
    }

    /// <summary>Kartın herhangi bir yerine dokunmak da (düğmeler hariç) güncellemeyi kurar.</summary>
    private void UpdateCard_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) is not null) return;
        if (_c.Updater.UpdateReady || _c.Updater.UpdateAnnounced && !_c.Updater.UpdateFound) ApplyUpdate_Click(sender, e);
    }

    private static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        for (var x = d; x is not null; x = x is Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
            if (x is T t) return t;
        return null;
    }

    private void UpdateNotes_Click(object sender, RoutedEventArgs e)
    {
        bool open = UpdateNotes.Visibility != Visibility.Visible;
        UpdateNotes.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        UpdateNotesGlyph.Text = open ? "" : "";
    }

    // ===================== Başlatma =====================

    private async void StartPs5_Click(object sender, RoutedEventArgs e)
    {
        if (_c.Settings.RemotePlay.Client == Ps5Client.SonyApp && !_c.RemotePlay.Streaming && _rpCts is null)
        {
            await StartSonyRemotePlayAsync();
            return;
        }
        if (_c.RemotePlay.Streaming || _rpCts is not null)
        {
            await ToggleStreamAsync();
            return;
        }
        if (!_c.Settings.RemotePlay.IsPaired)
        {
            SelectTab("ps5");
            _c.Status("Önce PS5'i bir kez eşleştirin: Sony hesabıyla giriş yapın, PS5'te Aygıtı Eşle kodunu yazın.");
            return;
        }
        if (_c.LiveScreenRunning) _c.StopLiveScreen();
        if (_c.LiveRunning) _c.StopLive();
        await ToggleStreamAsync();
    }

    private bool _sonyWaiting;

    /// <summary>
    /// Sony PS Remote Play yolu: uygulamayı açar, PS5'e bağlanıp görüntü penceresi gelene kadar bekler (en çok 3 dk),
    /// sonra o pencereyi okuma kaynağı yapıp canlı çeviriyi başlatır. Çeviri açıkken basılırsa durdurur.
    /// </summary>
    private async Task StartSonyRemotePlayAsync()
    {
        if (_c.LiveRunning && _c.Settings.Source == CaptureSourceKind.Window)
        {
            _c.StopLive();
            return;
        }
        if (_sonyWaiting) { _sonyWaiting = false; _c.Status("PS Remote Play beklemesi bırakıldı."); return; }
        if (!SonyRemotePlay.Launch())
        {
            _c.Status("PS Remote Play bu bilgisayarda kurulu değil. Sony'nin sayfasından kurup yeniden dene.");
            SonyRemotePlay.OpenDownloadPage();
            return;
        }
        _sonyWaiting = true;
        _c.Status("PS Remote Play açıldı: oturum açıp PS5'e bağlan; görüntü gelince çeviri kendiliğinden başlar.");
        Capture.WindowInfo? w = null;
        for (int i = 0; i < 180 && _sonyWaiting; i++)
        {
            // Bağlanınca görüntü penceresi büyür; giriş ekranı küçük kalır.
            w = SonyRemotePlay.FindWindow();
            if (w is not null && i >= 2 && Native.Win32.ClientRectOnScreen(w.Handle) is var r && r.Width >= 640) break;
            w = null;
            await Task.Delay(1000);
        }
        bool waited = _sonyWaiting;
        _sonyWaiting = false;
        if (w is null)
        {
            if (waited) _c.Status("PS Remote Play penceresi bulunamadı. PS5'e bağlandıktan sonra yeniden PS5'te başlat'a bas.");
            return;
        }
        if (_c.LiveScreenRunning) _c.StopLiveScreen();
        if (_c.LiveRunning) _c.StopLive();
        _loading = true;
        _c.Settings.Source = CaptureSourceKind.Window;
        _c.Settings.WindowTitle = w.Title;
        SrcWindow.IsChecked = true;
        WindowBox.Text = w.Title;
        _loading = false;
        _c.SaveSettings();
        RefreshSummary();
        AddLog($"Kaynak: PS Remote Play penceresi ('{w.Title}').");
        _c.StartLive();
    }

    private void StartPc_Click(object sender, RoutedEventArgs e)
    {
        bool ps5 = _c.RemotePlay.Streaming || _rpCts is not null;
        if (_c.LiveRunning && !ps5)
        {
            _c.StopLive();
            return;
        }
        if (ps5) StopStream();
        if (_c.LiveScreenRunning) _c.StopLiveScreen();
        if (_c.LiveRunning) _c.StopLive();
        UseScreenSource();
        _c.StartLive();
    }

    /// <summary>PC'de oynanıyor: bu bilgisayarın ekranı okunur (önizleme de hemen ekranı gösterir).</summary>
    private void UseScreenSource()
    {
        if (_c.Settings.Source == CaptureSourceKind.Screen) return;
        _loading = true;
        _c.Settings.Source = CaptureSourceKind.Screen;
        SrcScreen.IsChecked = true;
        _loading = false;
        _c.SaveSettings();
        RefreshSummary();
    }

    // ===================== Nerede oynuyorsun? =====================

    private void WherePs5_Click(object sender, RoutedEventArgs e)
    {
        // Eşleştirilmişse doğrudan bağlan; değilse eşleştirmeyi adım adım anlat (sonunda PS5 sekmesi açılır).
        if (_c.Settings.RemotePlay.IsPaired || _c.Settings.RemotePlay.Client == Ps5Client.SonyApp) StartPs5_Click(sender, e);
        else ShowHowItWorks(HelpPath.Ps5);
    }

    private Overlay.PhoneWindow? _phoneWin;

    /// <summary>
    /// Oyun içi telefon çevirisi: ayrı pencereyi açar. Telefon alanı hiç seçilmediyse önce seçtirir (seçilince çeviri başlar);
    /// pencere zaten açıksa öne getirir, telefon çevirisi duruyorsa yeniden başlatır.
    /// </summary>
    private async void HomePhone_Click(object sender, RoutedEventArgs e)
    {
        // Alan hiç seçilmediyse önce seçilir (telefon penceresi seçicinin önünü kapatmasın); vazgeçilirse pencere açılmaz.
        if (_c.Settings.Phone.Region is null)
        {
            await _c.SelectPhoneRegionAsync();
            if (_c.Settings.Phone.Region is null) return;
        }
        if (_phoneWin is null)
        {
            _phoneWin = new Overlay.PhoneWindow(_c);
            _phoneWin.Closed += (_, _) => { _phoneWin = null; RefreshPhoneButton(); };
            _phoneWin.Show();
        }
        else
        {
            if (_phoneWin.WindowState == WindowState.Minimized) _phoneWin.WindowState = WindowState.Normal;
            _phoneWin.Activate();
        }
        if (!_c.PhoneRunning) _c.StartPhone();
        RefreshPhoneButton();
    }

    private void RefreshPhoneButton() =>
        HomePhoneText.Text = _c.PhoneRunning ? "Telefon çevriliyor" : "Telefon çevirisi";

    private void WherePc_Click(object sender, RoutedEventArgs e)
    {
        UseScreenSource();
        ShowHowItWorks(HelpPath.Pc);
    }

    private void WhereFull_Click(object sender, RoutedEventArgs e)
    {
        UseScreenSource();
        ShowHowItWorks(HelpPath.FullScreen);
    }

    private void StartFull_Click(object sender, RoutedEventArgs e)
    {
        if (_c.LiveScreenRunning)
        {
            _c.StopLiveScreen();
            return;
        }
        if (_c.RemotePlay.Streaming || _rpCts is not null) StopStream();
        if (_c.LiveRunning) _c.StopLive();
        _c.ToggleLiveScreen();
    }

    private void StopStream()
    {
        _rpCts?.Cancel();
        _c.RemotePlay.Stop();
        _rpAutoLive = false;
        RefreshRemotePlay();
    }

    // ===================== Türkçe dublaj =====================

    private void HomeDubbing_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var rp = _c.Settings.RemotePlay;
        rp.Dubbing = HomeDubbing.IsChecked == true;
        _c.SaveSettings();
        RefreshHome();
        // Açılınca önce kısa kurulum sihirbazı; capiche.gg ancak kullanıcı onaylayınca açılır.
        if (rp.Dubbing && !ShowDubbingWizard())
        {
            _loading = true;
            HomeDubbing.IsChecked = false;
            _loading = false;
            rp.Dubbing = false;
            _c.SaveSettings();
            RefreshHome();
            return;
        }
        if (!_c.RemotePlay.Streaming) return;
        // Uygulama içi görüntünün kendi penceresi yok: dublaj açılınca görüntü ayrı pencerede açılır, capiche.gg onu seçer.
        if (_c.RemotePlay.NativeStreaming)
        {
            if (rp.Dubbing) StreamWindow.ShowFor(_c.RemotePlay, this);
            return;
        }
        // Yayın chiaki penceresinde (görüntü kütüphanesi yüklenemedi): pencereyi görünür yap ya da yeniden gizle.
        if (rp.Dubbing) RemotePlayService.ShowNormal(_c.RemotePlay.Window);
        else if (rp.HideStreamWindow) RemotePlayService.Hide(_c.RemotePlay.Window);
    }

    /// <summary>PS5 görüntüsünü ayrı pencerede açar (dublajda capiche.gg bu pencereyi seçer). Remote Play açılmaz.</summary>
    private void HomeStreamWindow_Click(object sender, RoutedEventArgs e)
    {
        if (_c.RemotePlay.Streaming && !_c.RemotePlay.NativeStreaming)
        {
            // Görüntü kütüphanesi yüklenemedi, yayın chiaki penceresinde: onu öne getir.
            RemotePlayService.ShowNormal(_c.RemotePlay.Window);
            return;
        }
        StreamWindow.ShowFor(_c.RemotePlay, this);
        if (!_c.RemotePlay.Streaming)
            _c.Status("PS5 görüntüsü penceresi açıldı. \"PS5'te başlat\"a basınca görüntü bu pencerede de görünür.");
    }

    /// <summary>Türkçe dublaj kurulum sihirbazı. Onaylanırsa capiche.gg açılır ve true döner.</summary>
    private bool ShowDubbingWizard()
    {
        var s = _c.Settings;
        var w = new HowItWorksWindow(this, HelpPath.Dubbing, s.HotkeyLive, s.HotkeyLiveScreen, s.HotkeySelectRegion, wizard: true);
        w.ShowDialog();
        if (!w.Confirmed) return false;
        RemotePlayService.OpenDubbingSite();
        _c.Status("capiche.gg açıldı. Giriş yapın, sonra \"PS5'te başlat\"a basın ve sitede chiaki penceresini seçin.");
        return true;
    }

    private void HomePcAudio_Click(object sender, RoutedEventArgs e)
    {
        var rp = _c.Settings.RemotePlay;
        rp.PcAudio = !rp.PcAudio;
        _c.SaveSettings();
        RefreshPcAudio();
    }

    private void RefreshPcAudio()
    {
        bool on = _c.Settings.RemotePlay.PcAudio;
        HomePcAudioGlyph.Text = on ? "" : "";
        HomePcAudioGlyph.Foreground = on ? Teal : Brushes.Gray;
        HomePcAudio.ToolTip = on
            ? "Oyunun kendi sesi bilgisayardan da gelir. Dublajla karışıyorsa kapatın."
            : "Oyunun kendi sesi bilgisayarda kapalı (Türkçe dublaj net duyulsun). Açmak için basın.";
    }

    // ===================== Kısayollar ve kartlar =====================

    private void HomePlaceSubtitle_Click(object sender, RoutedEventArgs e) => SubWinEdit_Click(sender, e);

    private void ShowEvents_Click(object sender, RoutedEventArgs e)
    {
        HomeEvents.IsExpanded = true;
        HomeEvents.BringIntoView();
    }

    private void CardPs5_Click(object sender, RoutedEventArgs e) => SelectTab("ps5");
    private void CardEngine_Click(object sender, RoutedEventArgs e) => SelectTab("ceviri");

    // ===================== Nasıl çalışır? =====================

    private void HowItWorks_Click(object sender, RoutedEventArgs e)
    {
        var start = _c.Settings.RemotePlay.Dubbing ? HelpPath.Dubbing
            : _c.Settings.RemotePlay.IsPaired ? HelpPath.Ps5
            : HelpPath.Pc;
        ShowHowItWorks(start);
    }

    private void ShowHowItWorks(HelpPath start)
    {
        var s = _c.Settings;
        var w = new HowItWorksWindow(this, start, s.HotkeyLive, s.HotkeyLiveScreen, s.HotkeySelectRegion);
        w.ActionRequested += path =>
        {
            switch (path)
            {
                case HelpPath.Ps5: SelectTab("ps5"); break;
                case HelpPath.Pc: StartPc_Click(this, new RoutedEventArgs()); break;
                case HelpPath.FullScreen: StartFull_Click(this, new RoutedEventArgs()); break;
                case HelpPath.Dubbing: RemotePlayService.OpenDubbingSite(); break;
            }
        };
        w.ShowDialog();
    }

    // ===================== Altyazıyı nerede göster: PC (ayrı pencere), TV, telefon =====================

    private void RefreshShowOn()
    {
        bool on = _c.Settings.SubtitleWindow.Enabled;
        ShowOnPcTitle.Text = on ? "PC'de gösteriliyor" : "PC'de göster";
        ShowOnPcSub.Text = on ? "Ayrı pencere açık · kapatmak için tıkla" : "Ayrı pencere · ikinci monitör";
        ShowOnPc.BorderBrush = on ? Teal : (TryFindResource("ThemeBorder") as Brush ?? Brushes.Gray);
        bool srv = _c.Server.IsRunning;
        ShowOnPhoneSub.Text = srv ? "Açık · QR kodu göster" : "QR kodu okut";
        ShowOnTvSub.Text = srv ? "Açık · adresi göster" : "TV'nin tarayıcısında";
    }

    /// <summary>Ayrı altyazı penceresini açar/kapatır (ikinci monitör, kasa ekranı). Yeri Ayarlar › Görünüm'den ayarlanır.</summary>
    private void ShowOnPc_Click(object sender, RoutedEventArgs e)
    {
        bool on = SubWinToggle.IsChecked != true;
        SubWinToggle.IsChecked = on; // SubWin_Changed kaydeder ve pencereyi açar/kapatır
        AddLog(on ? "Ayrı altyazı penceresi açıldı. Yerini ve ekranını Görünüm & Altyazı sekmesinden seçebilirsin." : "Ayrı altyazı penceresi kapatıldı.");
        Dispatcher.BeginInvoke(RefreshShowOn);
    }

    private void ShowOnTv_Click(object sender, RoutedEventArgs e) => ShowOnDevice(tv: true);
    private void ShowOnPhone_Click(object sender, RoutedEventArgs e) => ShowOnDevice(tv: false);

    /// <summary>İkinci ekran sunucusunu açar ve QR kodlu pencereyi gösterir.</summary>
    private void ShowOnDevice(bool tv)
    {
        if (ServerToggle.IsChecked != true) ServerToggle.IsChecked = true; // Server_Changed kaydeder, sunucu açılır
        else _c.ApplyServer();
        RefreshServerInfo();
        RefreshShowOn();
        int port = _c.Settings.ServerPort;
        var urls = _c.Server.IsRunning
            ? Core.Server.SubtitleServer.LocalAddresses().Select(ip => $"http://{ip}:{port}/ekran").ToList()
            : new List<string>();
        var w = new ShowOnDeviceWindow(this, tv, urls, _c.Server.IsRunning ? null : _c.Server.LastError,
            async () => { await SystemCheck.AllowFirewall(port); AddLog("Güvenlik duvarı kuralı eklendi (ev/özel ağ)."); },
            () => SystemCheck.Open($"http://localhost:{port}/ekran"));
        w.ShowDialog();
    }
}
