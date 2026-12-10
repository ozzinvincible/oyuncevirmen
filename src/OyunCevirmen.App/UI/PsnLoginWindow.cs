using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using OyunCevirmen.App.Services;
using OyunCevirmen.Core.RemotePlay;

namespace OyunCevirmen.App.UI;

/// <summary>
/// Sony'nin kendi giriş sayfasını uygulamanın içinde açar. E-posta ve şifre yalnız Sony'nin sayfasına yazılır;
/// giriş bitince Sony'nin verdiği tek kullanımlık kod PSN hesap kimliğine çevrilir ve pencere kapanır.
/// </summary>
public sealed class PsnLoginWindow : Window
{
    private readonly WebView2 _web = new();
    private readonly TextBlock _info = new();
    private readonly TextBlock _host = new();
    private readonly TextBlock _hostState = new();
    private readonly Border _addressBar = new();
    private bool _handled;

    private static readonly Color Ok = Color.FromRgb(0x2F, 0xD3, 0xA8);
    private static readonly Color Bad = Color.FromRgb(0xFF, 0x5A, 0x5F);
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public PsnAuth.Account? Account { get; private set; }
    public string? Error { get; private set; }

    public PsnLoginWindow()
    {
        Title = "PlayStation hesabıyla giriş — Oyun Çevirmen";
        Width = 560;
        Height = 860;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.FromRgb(0x0E, 0x12, 0x18));

        // Uyarı: hangi hesap, şifre nereye gider.
        _info.TextWrapping = TextWrapping.Wrap;
        _info.Foreground = new SolidColorBrush(Color.FromRgb(0xF3, 0xE6, 0xCF));
        _info.FontSize = 13;
        _info.Inlines.Add(new Run("Yalnız PS5'e eklediğin İKİNCİ hesapla giriş yap. ") { FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xC9, 0x6B)) });
        _info.Inlines.Add(new Run("TV'de oynadığın kendi hesabınla girersen PS5 o oturumu kapatır ve altyazı çalışmaz."));
        _info.Inlines.Add(new LineBreak());
        _info.Inlines.Add(new LineBreak());
        _info.Inlines.Add(new Run("Şifren ve bilgilerin yalnız Sony'nin gerçek sitesine gider. ") { FontWeight = FontWeights.Bold });
        _info.Inlines.Add(new Run("Aşağıdaki adres sony.com (ya da sonyentertainmentnetwork.com) değilse hiçbir şey yazma. Oyun Çevirmen şifreni görmez, saklamaz ve senden asla başka bir yerde şifre istemez."));
        var warnIcon = new TextBlock { Text = "", FontFamily = IconFont, FontSize = 18, Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x3B)), Margin = new Thickness(0, 1, 12, 0) };
        DockPanel.SetDock(warnIcon, Dock.Left);
        var warning = new Border
        {
            Margin = new Thickness(14, 12, 14, 8), Padding = new Thickness(14, 12, 14, 12), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xB0, 0x3B)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xB0, 0x3B)),
            Child = new DockPanel { Children = { warnIcon, _info } },
        };

        // Adres çubuğu: açık sayfanın gerçek adresi; Sony'nin sayfası mı, değil mi.
        _host.FontSize = 13;
        _host.FontWeight = FontWeights.SemiBold;
        _host.Foreground = Brushes.White;
        _host.VerticalAlignment = VerticalAlignment.Center;
        _host.TextTrimming = TextTrimming.CharacterEllipsis;
        _hostState.FontSize = 12;
        _hostState.VerticalAlignment = VerticalAlignment.Center;
        _hostState.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(_hostState, Dock.Right);
        _addressBar.Margin = new Thickness(14, 0, 14, 10);
        _addressBar.Padding = new Thickness(12, 8, 12, 8);
        _addressBar.CornerRadius = new CornerRadius(10);
        _addressBar.BorderThickness = new Thickness(1);
        _addressBar.Child = new DockPanel { Children = { _hostState, _host } };
        ShowAddress(PsnAuth.LoginUrl());

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.Children.Add(warning);
        Grid.SetRow(_addressBar, 1);
        grid.Children.Add(_addressBar);
        Grid.SetRow(_web, 2);
        grid.Children.Add(_web);
        Content = grid;
        Loaded += async (_, _) => await StartAsync();
    }

    private async Task StartAsync()
    {
        try
        {
            var folder = Path.Combine(RemotePlayService.BaseDir, "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, folder);
            await _web.EnsureCoreWebView2Async(env);
            var core = _web.CoreWebView2;
            // Her girişte temiz oturum: başka hesapla girilebilsin.
            core.CookieManager.DeleteAllCookies();
            core.NavigationStarting += OnNavigationStarting;
            // Sony girişten sonra uygulamaya özel adrese (com.scee...://redirect) yönlendirir; Windows'un "uygulama aç"
            // sormasına fırsat vermeden kod burada alınır.
            core.LaunchingExternalUriScheme += (_, e) =>
            {
                if (!e.Uri.StartsWith(PsnAuth.RedirectUri, StringComparison.OrdinalIgnoreCase)) return;
                e.Cancel = true;
                HandleRedirect(e.Uri);
            };
            core.SourceChanged += (_, _) => ShowAddress(core.Source);
            core.NewWindowRequested += (_, e) => { e.Handled = true; core.Navigate(e.Uri); };
            core.Navigate(PsnAuth.LoginUrl());
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or COMException or InvalidOperationException or IOException)
        {
            Log.Error("PSN giriş penceresi", e);
            Error = "Giriş sayfası açılamadı. Windows'ta Microsoft Edge WebView2 bileşeni eksik olabilir (microsoft.com/edge/webview2).";
            Close();
        }
    }

    /// <summary>Adres çubuğunu günceller: Sony'nin HTTPS sayfasıysa yeşil kilit, değilse kırmızı uyarı.</summary>
    private void ShowAddress(string url)
    {
        var ok = PsnAuth.IsSonyPage(url);
        _host.Inlines.Clear();
        _host.Inlines.Add(new Run(ok ? "  " : "  ") { FontFamily = IconFont, Foreground = new SolidColorBrush(ok ? Ok : Bad) });
        _host.Inlines.Add(new Run(Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url));
        _hostState.Text = ok ? "Sony'nin gerçek sayfası" : "Sony sayfası değil — şifre yazma!";
        _hostState.Foreground = new SolidColorBrush(ok ? Ok : Bad);
        _hostState.FontWeight = ok ? FontWeights.Normal : FontWeights.Bold;
        var c = ok ? Ok : Bad;
        _addressBar.Background = new SolidColorBrush(Color.FromArgb(0x1C, c.R, c.G, c.B));
        _addressBar.BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, c.R, c.G, c.B));
    }

    /// <summary>Geliştirme denemesi: sayfanın adresini ve başlığını döndürür, görüntüsünü PNG olarak kaydeder.</summary>
    internal async Task<string> SnapshotAsync(string path)
    {
        if (_web.CoreWebView2 is not { } core) return Error ?? "WebView2 hazır değil";
        await using (var fs = File.Create(path))
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
        return core.Source + Environment.NewLine + core.DocumentTitle;
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!e.Uri.StartsWith(PsnAuth.RedirectUri, StringComparison.OrdinalIgnoreCase)) return;
        e.Cancel = true;
        HandleRedirect(e.Uri);
    }

    private async void HandleRedirect(string uri)
    {
        if (_handled) return;
        _handled = true;
        var code = PsnAuth.CodeFromRedirect(uri);
        if (code is null)
        {
            Error = "Sony girişi iptal edildi ya da tamamlanamadı.";
            Close();
            return;
        }
        _info.Inlines.Clear();
        _info.Text = "Giriş tamam, hesap bilgisi alınıyor…";
        _web.Visibility = Visibility.Collapsed;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            Account = await PsnAuth.ExchangeAsync(http, code);
            DialogResult = true;
        }
        catch (Exception ex) when (ex is RemotePlayException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or KeyNotFoundException or FormatException)
        {
            Log.Error("PSN hesap kimliği", ex);
            Error = ex is RemotePlayException ? ex.Message : "PSN hesap bilgisi alınamadı: " + ex.Message;
            Close();
        }
    }
}
