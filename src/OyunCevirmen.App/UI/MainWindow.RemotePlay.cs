using System.IO;
using System.Windows;
using System.Windows.Media;
using OyunCevirmen.App.Services;
using OyunCevirmen.Core.RemotePlay;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.UI;

/// <summary>PS5 sekmesindeki uygulama içi Uzaktan Oynatma adımları: Sony girişi, eşleştirme, görüntü aktarma.</summary>
public partial class MainWindow
{
    private CancellationTokenSource? _rpCts;
    /// <summary>Canlı çeviri PS5 görüntüsü gelince bizim tarafımızdan açıldı (aktarım bitince kapatılır).</summary>
    private bool _rpAutoLive;

    private void SetupRemotePlayUi()
    {
        var rp = _c.Settings.RemotePlay;
        _loading = true;
        RpEmbedded.IsChecked = rp.Embedded;
        RpWake.IsChecked = rp.WakeConsole;
        if (rp.Host.Length > 0) RpConsole.Text = rp.Host;
        _loading = false;
        _c.RemotePlay.Changed += () => Dispatcher.InvokeAsync(RefreshRemotePlay);
        RefreshRemotePlay();
    }

    private void RefreshRemotePlay()
    {
        RefreshPsnPresence();
        var svc = _c.RemotePlay;
        var rp = _c.Settings.RemotePlay;
        bool account = svc.HasAccount;
        RpAccountText.Text = account
            ? $"Giriş yapılan hesap: {(rp.OnlineId.Length > 0 ? rp.OnlineId : "(adı alınamadı)")}. PS5'te Aygıtı Eşle ekranını BU hesapla açın; ikinci hesap değilse \"Başka hesapla giriş\"e basın."
            : "PS5'e eklediğiniz İKİNCİ hesapla giriş yapın; TV'de oynadığınız kendi hesabınızla altyazı çalışmaz. Şifreniz yalnız Sony'nin gerçek sitesine (sony.com) gider, uygulamaya gelmez.";
        RpLoginButton.Content = account ? "Başka hesapla giriş" : "Sony hesabıyla giriş yap";
        RpPairText.Text = rp.IsPaired
            ? $"Eşleştirildi: {(rp.Nickname.Length > 0 ? rp.Nickname : "PS5")} ({rp.Host}). Yeniden eşleştirmek için yeni kodu yazıp Eşleştir'e basın."
            : "PS5'te ikinci hesapla oturum açın: Ayarlar › Sistem › Uzaktan Oynatma › Aygıtı Eşle. Ekranda çıkan 8 haneli kodu aşağıya yazın (kod ekranı açık kalsın).";
        RpPairButton.IsEnabled = account && !svc.Busy;
        RpStreamButton.IsEnabled = rp.IsPaired && (!svc.Busy || svc.Streaming || _rpCts is not null);
        RpStreamButton.Content = svc.Streaming ? "■  Aktarımı durdur" : svc.Busy ? "■  Vazgeç" : "▶  Görüntüyü aktar";
        RpRevealButton.IsEnabled = svc.Streaming;
        RpRevealButton.Visibility = RemotePlayService.InAppVideo && !rp.Dubbing ? Visibility.Collapsed : Visibility.Visible;
        RpForgetButton.IsEnabled = rp.IsPaired || account;
        RpBadge.Text = svc.Streaming ? "● Görüntü aktarılıyor" : rp.IsPaired ? "Eşleştirildi" : "";
        RpStatus.Text = svc.Status;
        if (svc.StatusIsError) RpStatus.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x7A));
        else RpStatus.ClearValue(ForegroundProperty);
        RpProgress.Visibility = svc.Progress >= 0 ? Visibility.Visible : Visibility.Collapsed;
        if (svc.Progress >= 0) RpProgress.Value = svc.Progress;
        RefreshHome();
        PreviewPs5.Content = svc.Streaming ? "■ PS5 aktarımını durdur" : "🎮 PS5 görüntüsünü aktar";
        // Aktarım bitti: kendiliğinden açtığımız canlı çeviriyi de kapat (yoksa okuma eski pencere kaynağına döner).
        if (!svc.Streaming && !svc.Busy && _rpAutoLive)
        {
            _rpAutoLive = false;
            if (_c.LiveRunning) _c.StopLive();
        }
    }

    private void ShowRpError(string message)
    {
        _c.RemotePlay.ReportError(message);
        AddLog(message);
    }

    private static void ClearRpError() { }

    private void RpLogin_Click(object sender, RoutedEventArgs e)
    {
        ClearRpError();
        var w = new PsnLoginWindow { Owner = this };
        if (w.ShowDialog() == true && w.Account is { } account)
        {
            _c.RemotePlay.SetAccount(account);
            // Aynı girişin oturum anahtarı PS5'te açık oyunu tanımak için de kullanılır (ikinci giriş istenmez).
            if (_c.Presence.Connect(account))
            {
                _c.Games?.CheckPs5Soon();
                PsnSuccessDialog.Show(this, account.OnlineId);
            }
            AddLog("PlayStation hesabı bağlandı.");
            if (!_c.Settings.RemotePlay.IsPaired) _ = SearchConsolesAsync(quiet: true);
        }
        else if (w.Error is { } err) ShowRpError(err);
        RefreshRemotePlay();
    }

    /// <summary>
    /// Anahtarı saklanmamış eski eşleştirmeler için: 1. adımdaki Sony girişinin aynısı. Hesap zaten bağlıysa
    /// eşleştirme bilgisine dokunulmaz, yalnız oturum anahtarı alınır.
    /// </summary>
    /// <summary>Yeniden giriş uyarısından: PS5 sekmesini açar ve Sony girişini başlatır.</summary>
    public void StartPsnRelogin()
    {
        SelectTab("ps5");
        PsnPresence_Click(this, new RoutedEventArgs());
    }

    private void PsnPresence_Click(object sender, RoutedEventArgs e)
    {
        if (!_c.RemotePlay.HasAccount) { RpLogin_Click(sender, e); return; }
        var w = new PsnLoginWindow { Owner = this };
        if (w.ShowDialog() == true && w.Account is { } account)
        {
            if (_c.Presence.Connect(account))
            {
                AddLog($"PS5'te açık oyunu tanıma açıldı{(account.OnlineId.Length > 0 ? ": " + account.OnlineId : "")}.");
                _c.Games?.CheckPs5Soon();
                PsnSuccessDialog.Show(this, account.OnlineId);
            }
            else AddLog("Sony oturum anahtarı vermedi; açık oyun tanınamayacak.");
        }
        else if (w.Error is { } err) AddLog(err);
        RefreshPsnPresence();
    }

    private void PsnPresenceOff_Click(object sender, RoutedEventArgs e)
    {
        _c.Presence.Disconnect();
        AddLog("PS5'te açık oyunu tanıma kapatıldı; Sony oturum anahtarı silindi.");
        RefreshPsnPresence();
    }

    private void RefreshPsnPresence()
    {
        var rp = _c.Settings.RemotePlay;
        bool on = _c.Presence.Enabled;
        // Bağlıyken düğme gizlenir; eskiden eşleştirilmiş (anahtarı saklanmamış) hesapta bir kez yeniden giriş istenir.
        PsnPresenceButton.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        PsnPresenceButton.Content = _c.RemotePlay.HasAccount ? "Bir kez yeniden giriş yap" : "Sony hesabıyla giriş yap";
        PsnPresenceOff.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        var status = _c.Presence.Status;
        PsnPresenceText.Text = on
            ? $"Açık: {(rp.PresenceOnlineId.Length > 0 ? rp.PresenceOnlineId : "PSN hesabı")} hesabıyla" + (status.Length > 0 ? " · " + status : "")
            : _c.RemotePlay.HasAccount
                ? "Kapalı: hesabın bu özellik gelmeden bağlanmış; oturum anahtarı için bir kez yeniden giriş gerekiyor." + (status.Length > 0 ? " " + status : "")
                : "Kapalı: yukarıdaki 1. adımda Sony hesabıyla giriş yapınca kendiliğinden açılır." + (status.Length > 0 ? " " + status : "");
        RefreshPsnAccount();
    }

    private async void RpSearch_Click(object sender, RoutedEventArgs e) => await SearchConsolesAsync(quiet: false);

    private async Task SearchConsolesAsync(bool quiet)
    {
        ClearRpError();
        _c.RemotePlay.ReportStatus("Ağda PS5 aranıyor…");
        try
        {
            var typed = RpConsole.Text.Trim();
            var found = await Ps5Discovery.SearchAsync(TimeSpan.FromSeconds(2.5), typed.Length > 0 ? typed : null);
            var ps5 = found.Where(c => c.IsPs5).ToList();
            RpConsole.Items.Clear();
            foreach (var c in ps5) RpConsole.Items.Add(c.Address);
            if (ps5.Count == 0)
            {
                if (!quiet) ShowRpError("Ağda PS5 bulunamadı. PS5 açık ve bilgisayarla aynı ağda mı? Bulunamıyorsa IP adresini kutuya yazın (PS5: Ayarlar › Ağ › Bağlantı Durumu).");
                else _c.RemotePlay.ReportStatus("");
                return;
            }
            RpConsole.Text = ps5[0].Address;
            _c.RemotePlay.ReportStatus(string.Join("  ·  ", ps5.Select(c => $"{c.Name} ({c.Address}, {(c.Awake ? "açık" : "dinlenme modunda")})")));
        }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or InvalidOperationException)
        {
            ShowRpError("PS5 aranamadı: " + ex.Message);
        }
    }

    private async void RpPair_Click(object sender, RoutedEventArgs e)
    {
        ClearRpError();
        var host = RpConsole.Text.Trim();
        if (host.Length == 0)
        {
            await SearchConsolesAsync(quiet: false);
            host = RpConsole.Text.Trim();
            if (host.Length == 0) return;
        }
        try
        {
            var result = await _c.RemotePlay.PairAsync(host, RpPin.Text, CancellationToken.None);
            RpPin.Text = "";
            AddLog($"PS5 eşleştirildi: {result.Nickname}.");
        }
        catch (RemotePlayException ex) { ShowRpError(ex.Message); }
        catch (Exception ex) when (ex is System.Net.Sockets.SocketException or IOException or FormatException)
        {
            Log.Error("PS5 eşleştirme", ex);
            ShowRpError("Eşleştirme başarısız: " + ex.Message);
        }
        RefreshRemotePlay();
    }

    private async void RpStream_Click(object sender, RoutedEventArgs e) => await ToggleStreamAsync();

    private async void PreviewPs5_Click(object sender, RoutedEventArgs e)
    {
        if (!_c.Settings.RemotePlay.IsPaired && !_c.RemotePlay.Streaming)
        {
            SelectTab("ps5");
            return;
        }
        await ToggleStreamAsync();
    }

    private async Task ToggleStreamAsync()
    {
        var svc = _c.RemotePlay;
        if (svc.Streaming || _rpCts is not null)
        {
            _rpCts?.Cancel();
            svc.Stop();
            RefreshRemotePlay();
            return;
        }
        ClearRpError();
        _rpCts = new CancellationTokenSource();
        RefreshRemotePlay();
        try
        {
            await svc.StartAsync(_rpCts.Token);
            OnRemoteStreamStarted();
        }
        catch (OperationCanceledException) { _c.RemotePlay.ReportStatus("Vazgeçildi."); }
        catch (RemotePlayException ex) { ShowRpError(ex.Message); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or System.Net.Sockets.SocketException or InvalidOperationException)
        {
            Log.Error("PS5 görüntü aktarma", ex);
            ShowRpError("Görüntü aktarılamadı: " + ex.Message);
        }
        finally
        {
            _rpCts?.Dispose();
            _rpCts = null;
            RefreshRemotePlay();
        }
    }

    /// <summary>Görüntü geldi: okuma kaynağı o olsun, altyazı görünür bir yerde çıksın, canlı önizlemeye geçilsin.</summary>
    private void OnRemoteStreamStarted()
    {
        var s = _c.Settings;
        _loading = true;
        s.Source = CaptureSourceKind.Window;
        SrcWindow.IsChecked = true;
        // Yayın penceresi ekran dışında: çeviri oyunun üstüne çizilemez, ayrı altyazı penceresi açılsın.
        if (s.RemotePlay.HideStreamWindow && !s.SubtitleWindow.Enabled)
        {
            s.SubtitleWindow.Enabled = true;
            SubWinToggle.IsChecked = true;
            AddLog("Altyazı ayrı pencerede gösterilecek (yeri Ayarlar › Görünüm'den değiştirilebilir).");
        }
        _loading = false;
        _c.SaveSettings();
        RefreshSummary();
        AddLog("PS5 görüntüsü uygulamaya aktarılıyor; okuma kaynağı PS5.");
        // Türkçe dublaj açıksa capiche.gg'nin seçebileceği ayrı görüntü penceresi açılır.
        if (s.RemotePlay.Dubbing && _c.RemotePlay.NativeStreaming) StreamWindow.ShowFor(_c.RemotePlay, this);
        // Görüntü geldi: canlı altyazı çevirisi de kendiliğinden başlasın (F10'a ayrıca basmak gerekmesin).
        if (!_c.LiveRunning)
        {
            _c.StartLive();
            _rpAutoLive = _c.LiveRunning;
            if (_rpAutoLive) AddLog($"Canlı altyazı çevirisi açıldı ({s.HotkeyLive} ile kapatabilirsiniz). Çeviri ayrı altyazı penceresinde görünür.");
        }
        // Ana sayfadan başlatıldıysa orada kal: görüntü ve çeviri ana sayfanın önizlemesinde de görünür.
        if (Tabs.SelectedItem is not System.Windows.Controls.TabItem { Tag: "ana" }) SelectTab("kaynak");
    }

    private void RpReveal_Click(object sender, RoutedEventArgs e) => _c.RemotePlay.Reveal();

    private void RpOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var rp = _c.Settings.RemotePlay;
        rp.Embedded = RpEmbedded.IsChecked == true;
        rp.WakeConsole = RpWake.IsChecked == true;
        _c.SaveSettings();
        if (_c.RemotePlay.Streaming && rp.HideStreamWindow) RemotePlayService.Hide(_c.RemotePlay.Window);
        else if (_c.RemotePlay.Streaming) _c.RemotePlay.Reveal();
    }

    private void RpForget_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "PS5 eşleştirmesi ve Sony hesabı bağlantısı bu bilgisayardan silinsin mi? (PS5'teki kaydı Ayarlar › Sistem › Uzaktan Oynatma'dan kaldırabilirsiniz.)",
                "Oyun Çevirmen", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _c.RemotePlay.Forget();
        RpConsole.Text = "";
        RefreshRemotePlay();
    }
}
