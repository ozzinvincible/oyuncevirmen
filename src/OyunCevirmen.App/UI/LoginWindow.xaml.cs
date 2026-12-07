using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OyunCevirmen.App.Services;

namespace OyunCevirmen.App.UI;

/// <summary>Giriş / kayıt penceresi. Başarılı girişte DialogResult = true.</summary>
public partial class LoginWindow : Window
{
    private readonly AuthService _auth;
    private CancellationTokenSource? _googleCts;

    /// <param name="required">Açılıştaki zorunlu giriş: "Daha sonra" yerine "Çıkış" (uygulama kapanır).</param>
    public LoginWindow(AuthService auth, string reason, bool required)
    {
        _auth = auth;
        InitializeComponent();
        Reason.Text = reason;
        if (required) Heading.Text = "Oyun Çevirmen'e hoş geldin";
        LaterButton.Content = required ? "Çıkış" : "Daha sonra";
        Loaded += (_, _) => EmailBox.Focus();
        Closed += (_, _) => _googleCts?.Cancel();
    }

    private void SetBusy(bool busy)
    {
        Busy.Visibility = busy ? Visibility.Visible : Visibility.Hidden;
        GoogleButton.IsEnabled = SignInButton.IsEnabled = SignUpButton.IsEnabled = !busy;
        EmailBox.IsEnabled = PasswordBox.IsEnabled = !busy;
    }

    private void Show(string text, bool error)
    {
        Message.Text = text;
        Message.Foreground = error ? new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x80)) : new SolidColorBrush(Color.FromRgb(0x9C, 0xE6, 0xA8));
    }

    private async Task RunAsync(Func<Task> action)
    {
        SetBusy(true);
        Show("", false);
        try
        {
            await action();
        }
        catch (AuthException e) { Show(e.Message, true); }
        catch (OperationCanceledException) { Show("İşlem iptal edildi.", true); }
        catch (Exception e)
        {
            Log.Error("Giriş", e);
            Show("Sunucuya ulaşılamadı. İnternet bağlantınızı kontrol edin.", true);
        }
        finally { SetBusy(false); }
        if (_auth.SignedIn && IsLoaded && IsVisible) DialogResult = true;
    }

    private async void SignIn_Click(object sender, RoutedEventArgs e) =>
        await RunAsync(() => _auth.SignInAsync(EmailBox.Text, PasswordBox.Password, CancellationToken.None));

    private async void SignUp_Click(object sender, RoutedEventArgs e) =>
        await RunAsync(async () =>
        {
            var msg = await _auth.SignUpAsync(EmailBox.Text, PasswordBox.Password, CancellationToken.None);
            Show(msg, false);
        });

    private async void Google_Click(object sender, RoutedEventArgs e)
    {
        _googleCts = new CancellationTokenSource();
        Show("Tarayıcıda Google giriş sayfası açıldı. Hesabınızı seçin; bitince buraya otomatik dönülür.", false);
        await RunAsync(() => _auth.SignInWithGoogleAsync(_googleCts.Token));
    }

    private async void Forgot_Click(object sender, RoutedEventArgs e) =>
        await RunAsync(async () =>
        {
            await _auth.SendPasswordResetAsync(EmailBox.Text, CancellationToken.None);
            Show("Şifre sıfırlama bağlantısı e-postanıza gönderildi.", false);
        });

    private void Password_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) SignIn_Click(sender, e);
    }

    private void Later_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
