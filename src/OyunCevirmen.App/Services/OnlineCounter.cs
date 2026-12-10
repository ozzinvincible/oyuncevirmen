using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.Services;

/// <summary>
/// "Şu an X kişi kullanıyor · son 24 saatte Y kişi" sayacı. Uygulama açıkken 4 dakikada bir sayaç sunucusuna yalnız
/// kurulumun rastgele numarasını, sürümü ve (giriş yapılmışsa) hesabın e-postasını bildirir; yönetim panelinde
/// "şu an açık" listesi bunlarla gösterilir. Kullanıcı katılmayı kapatırsa sayılmaz, sayıları yalnız okur.
/// </summary>
public sealed class OnlineCounter : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan Stale = TimeSpan.FromMinutes(12);

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private readonly CancellationTokenSource _cts = new();
    private readonly Func<AppSettings> _settings;
    private DateTime _updatedAt;

    public int? Online { get; private set; }
    public int? Day { get; private set; }

    /// <summary>Sayılar değişti (iş parçacığı havuzundan tetiklenir).</summary>
    public event Action? Changed;

    private readonly Func<string>? _version;
    private readonly Func<string?>? _account;

    public OnlineCounter(Func<AppSettings> settings, Func<string>? version = null, Func<string?>? account = null)
    {
        _settings = settings;
        _version = version;
        _account = account;
    }

    public static bool Available => CounterConfig.Enabled;

    /// <summary>Kurulumun rastgele numarası (yoksa üretilir). Kişiye ya da donanıma bağlı değildir.</summary>
    public static bool EnsureInstallId(AppSettings s)
    {
        if (s.InstallId.Length == 32) return false;
        s.InstallId = Guid.NewGuid().ToString("N");
        return true;
    }

    public void Start()
    {
        if (!Available) return;
        _ = Task.Run(LoopAsync);
    }

    /// <summary>Katılım ayarı değişti: hemen bir kez daha sor.</summary>
    public void Poke() => _poke.TrySetResult();

    private TaskCompletionSource _poke = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task LoopAsync()
    {
        try { await Task.Delay(TimeSpan.FromSeconds(4), _cts.Token); }
        catch (OperationCanceledException) { return; }
        while (!_cts.IsCancellationRequested)
        {
            await OnceAsync();
            _poke = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            try { await Task.WhenAny(Task.Delay(Interval, _cts.Token), _poke.Task); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task OnceAsync()
    {
        try
        {
            var s = _settings();
            HttpResponseMessage response = s.InstallId.Length == 32
                ? await _http.PostAsJsonAsync(CounterConfig.Url + "/ping", new { id = s.InstallId, surum = _version?.Invoke() ?? "", eposta = _account?.Invoke() ?? "" }, _cts.Token)
                : await _http.GetAsync(CounterConfig.Url + "/sayi", _cts.Token);
            using (response)
            {
                response.EnsureSuccessStatusCode();
                var counts = await response.Content.ReadFromJsonAsync<Counts>(_cts.Token);
                if (counts is null) return;
                Online = Math.Max(1, counts.Online);
                Day = Math.Max(Online.Value, counts.Day);
                _updatedAt = DateTime.UtcNow;
                Changed?.Invoke();
            }
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested) { }
        catch (Exception e)
        {
            // Sunucuya ulaşılamadı ya da günlük sınır doldu: eski sayı bir süre kalır, sonra satır gizlenir.
            Log.Info("Çevrimiçi sayaç: " + e.Message);
            if (Online is not null && DateTime.UtcNow - _updatedAt > Stale)
            {
                Online = null;
                Day = null;
                Changed?.Invoke();
            }
        }
    }

    /// <summary>Yalnız ekran görüntüsü aracı için: sunucuya sormadan örnek sayılar.</summary>
    internal void SetPreview(int online, int day)
    {
        Online = online;
        Day = day;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _http.Dispose();
    }

    private sealed record Counts([property: JsonPropertyName("online")] int Online, [property: JsonPropertyName("day")] int Day);
}
