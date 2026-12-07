using System.Windows;
using System.Windows.Threading;
using OyunCevirmen.App.UI;

namespace OyunCevirmen.App.Services;

/// <summary>
/// Hesap zorunluluğu: uygulama açılırken giriş ister (Google ya da e-posta ile ücretsiz hesap), çeviri başlamadan önce
/// oturumu denetler. Hesap sistemi yapılandırılmamışsa (AuthConfig boş) her şeye izin verir.
/// </summary>
public sealed class AccessManager
{
    private readonly AppController _c;
    private readonly Dispatcher _ui;
    private bool _loginOpen;

    public AuthService Auth { get; }
    public bool Enabled => Auth.Enabled;
    public bool SignedIn => Auth.SignedIn;
    /// <summary>Giriş penceresi şu an açık mı (ikinci kez açılmasın).</summary>
    public bool LoginOpen => _loginOpen;

    /// <summary>Hesap durumu değişti (arayüzü yenilemek için).</summary>
    public event Action? Changed;

    public AccessManager(AppController controller, Dispatcher ui)
    {
        _c = controller;
        _ui = ui;
        Auth = new AuthService();
        Auth.Changed += () => _ui.InvokeAsync(() => Changed?.Invoke());
        _c.AccessCheck = Check;
        if (!Auth.Enabled) return;
        _ = Auth.RefreshIfNeededAsync(CancellationToken.None);
    }

    /// <summary>Ana sayfadaki hesap kartı için tek satırlık durum.</summary>
    public (string Title, string Detail) Describe()
    {
        if (!Enabled) return ("", "");
        if (Auth.Session is { } s)
            return ($"Giriş yapıldı: {s.Email}",
                    s.Provider == "google" ? "Google hesabıyla. Tüm özellikler açık." : "E-posta hesabıyla. Tüm özellikler açık.");
        return ("Giriş yapılmadı", "Çeviri için ücretsiz hesapla giriş yapın (Google ile tek tık).");
    }

    /// <summary>AppController çeviri başlatmadan önce çağırır.</summary>
    private bool Check()
    {
        if (!Enabled || Auth.SignedIn) return true;
        if (!_ui.CheckAccess()) return _ui.Invoke(Check);
        return RequestLogin("Çeviriye başlamak için giriş yapın ya da ücretsiz kayıt olun.");
    }

    /// <summary>Açılışta çağrılır: oturum yoksa giriş penceresini zorunlu açar. Giriş yapılmazsa false (uygulama kapanır).</summary>
    public bool EnsureSignedIn() =>
        !Enabled || Auth.SignedIn
        || RequestLogin("Oyun Çevirmen'i kullanmak için giriş yap ya da ücretsiz kayıt ol. Google hesabınla tek tıkla girebilirsin.", required: true);

    /// <summary>Giriş penceresini açar. Giriş yapıldıysa true döner.</summary>
    public bool RequestLogin(string? reason = null, bool required = false)
    {
        if (!Enabled) return true;
        if (_loginOpen) return false;
        _loginOpen = true;
        try
        {
            reason ??= "Hesap ücretsizdir ve tüm özellikleri açar.";
            var w = new LoginWindow(Auth, reason, required);
            var owner = Application.Current?.Windows.OfType<MainWindow>().FirstOrDefault(m => m.IsVisible);
            if (owner is not null) w.Owner = owner;
            else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            w.ShowDialog();
        }
        finally
        {
            _loginOpen = false;
        }
        Changed?.Invoke();
        if (Auth.SignedIn) _c.Status($"Giriş yapıldı: {Auth.Session!.Email}", 3);
        return Auth.SignedIn;
    }

    public async Task SignOutAsync()
    {
        _c.StopAll();
        await Auth.SignOutAsync();
        Changed?.Invoke();
    }

    public void Save() { }
}
