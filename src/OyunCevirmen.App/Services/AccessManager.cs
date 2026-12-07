using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using OyunCevirmen.App.UI;

namespace OyunCevirmen.App.Services;

/// <summary>
/// Hesap ve deneme süresini bir araya getirir: çeviri başlamadan önce izin verir ya da giriş penceresini açar,
/// çeviri çalışırken deneme süresini sayar, süre bitince çeviriyi durdurur.
/// Hesap sistemi yapılandırılmamışsa (AuthConfig boş) her şeye izin verir.
/// </summary>
public sealed class AccessManager
{
    private readonly AppController _c;
    private readonly Dispatcher _ui;
    private readonly DispatcherTimer? _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TimeSpan _lastTick;
    private bool _loginOpen;
    private bool _warned;
    private int _ticks;

    public AuthService Auth { get; }
    public TrialTracker? Trial { get; }
    public bool Enabled => Auth.Enabled;
    public bool SignedIn => Auth.SignedIn;

    /// <summary>Hesap durumu ya da kalan süre değişti (arayüzü yenilemek için).</summary>
    public event Action? Changed;

    public AccessManager(AppController controller, Dispatcher ui)
    {
        _c = controller;
        _ui = ui;
        Auth = new AuthService();
        Auth.Changed += () => _ui.InvokeAsync(() => Changed?.Invoke());
        _c.AccessCheck = Check;
        if (!Auth.Enabled) return;

        Trial = new TrialTracker(AuthConfig.TrialMinutes);
        _timer = new DispatcherTimer(DispatcherPriority.Background, ui) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Tick();
        _lastTick = _clock.Elapsed;
        _timer.Start();
        _ = Auth.RefreshIfNeededAsync(CancellationToken.None);
    }

    /// <summary>Ana sayfadaki hesap kartı için tek satırlık durum.</summary>
    public (string Title, string Detail) Describe()
    {
        if (!Enabled) return ("", "");
        if (Auth.Session is { } s)
            return ($"Giriş yapıldı: {s.Email}",
                    s.Provider == "google" ? "Google hesabıyla. Tüm özellikler açık." : "E-posta hesabıyla. Tüm özellikler açık.");
        var t = Trial!;
        return t.Expired
            ? ("Deneme süresi doldu", "Çeviriye devam etmek için ücretsiz hesap oluşturun ya da giriş yapın (Google ile tek tık).")
            : ($"Deneme sürümü: {t.RemainingText}",
               $"Kayıt olmadan {AuthConfig.TrialMinutes} dakika çeviri yapabilirsiniz (yalnızca çeviri çalışırken sayılır). Hesap ücretsizdir.");
    }

    private void Tick()
    {
        var now = _clock.Elapsed;
        // Bilgisayar uykudan dönerse aradaki süre sayılmasın.
        var delta = Math.Min((now - _lastTick).TotalSeconds, 3);
        _lastTick = now;
        if (Auth.SignedIn || Trial is null || !_c.IsActive) return;

        Trial.Add(delta);
        if (++_ticks % 30 == 0) Changed?.Invoke();

        if (!_warned && Trial.Remaining.TotalMinutes <= 5 && !Trial.Expired)
        {
            _warned = true;
            _c.Status($"Deneme süresinin bitmesine {Math.Ceiling(Trial.Remaining.TotalMinutes):0} dakika kaldı. Ücretsiz hesapla sınırsız devam edin.", 5);
        }
        if (Trial.Expired)
        {
            _c.StopAll();
            Changed?.Invoke();
            RequestLogin($"{AuthConfig.TrialMinutes} dakikalık deneme süreniz doldu. Çevirmeye devam etmek için ücretsiz bir hesap oluşturun ya da giriş yapın.", true);
        }
    }

    /// <summary>AppController çeviri başlatmadan önce çağırır.</summary>
    private bool Check()
    {
        if (!Enabled || Auth.SignedIn || Trial is null || !Trial.Expired) return true;
        if (!_ui.CheckAccess()) return _ui.Invoke(Check);
        return RequestLogin("Deneme süreniz doldu. Çevirmeye devam etmek için ücretsiz bir hesap oluşturun ya da giriş yapın.", true);
    }

    /// <summary>Giriş penceresini açar. Giriş yapıldıysa true döner.</summary>
    public bool RequestLogin(string? reason = null, bool trialExpired = false)
    {
        if (!Enabled) return true;
        if (_loginOpen) return false;
        _loginOpen = true;
        try
        {
            reason ??= Trial is { Expired: false } t
                ? $"Hesap ücretsizdir ve tüm özellikleri süresiz açar. Şu an {t.RemainingText}."
                : "Hesap ücretsizdir ve tüm özellikleri süresiz açar.";
            var w = new LoginWindow(Auth, reason, trialExpired);
            var owner = Application.Current?.Windows.OfType<MainWindow>().FirstOrDefault(m => m.IsVisible);
            if (owner is not null) w.Owner = owner;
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

    public void Save() => Trial?.Save();
}
