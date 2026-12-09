using System.Net.Http;
using System.Net.Http.Json;
using OyunCevirmen.Core.Translation;

namespace OyunCevirmen.App.Services;

/// <summary>
/// Hazır yamada olmayan diyalog satırlarını topluluk havuzuna (oyuncevirmen.com/api/havuz.php) toplu gönderir.
/// Yalnız İngilizce satır ve oyunun kimliği gider; 5 dakikada bir ya da 50 satır birikince gönderilir.
/// </summary>
public sealed class PoolReporter
{
    public const string Url = "https://oyuncevirmen.com/api/havuz.php";
    private static readonly HttpClient Http = CreateHttp();
    private readonly PoolQueue _queue = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private int _started;
    private readonly Func<string> _version;

    public PoolReporter(Func<string> version) => _version = version;

    public int Sent { get; private set; }

    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("OyunCevirmen");
        return h;
    }

    public void Add(string gameId, string text)
    {
        if (!_queue.Add(gameId, text)) return;
        if (Interlocked.Exchange(ref _started, 1) == 0) _ = Task.Run(LoopAsync);
        if (_queue.Count >= PoolQueue.BatchSize) Wake();
    }

    private void Wake()
    {
        try { if (_wake.CurrentCount == 0) _wake.Release(); } catch (SemaphoreFullException) { }
    }

    /// <summary>Kapanırken kuyruktakileri hemen göndermeyi dener.</summary>
    public Task FlushAsync() => SendAllAsync();

    private async Task LoopAsync()
    {
        while (true)
        {
            await _wake.WaitAsync(TimeSpan.FromMinutes(5));
            await SendAllAsync();
        }
    }

    private async Task SendAllAsync()
    {
        while (_queue.Take() is { } batch)
        {
            try
            {
                using var res = await Http.PostAsJsonAsync(Url, new { oyun = batch.Game, satirlar = batch.Lines, surum = _version() });
                if (!res.IsSuccessStatusCode)
                {
                    if ((int)res.StatusCode >= 500 || (int)res.StatusCode == 429) _queue.Return(batch.Game, batch.Lines);
                    return;
                }
                Sent += batch.Lines.Count;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                _queue.Return(batch.Game, batch.Lines);
                return;
            }
        }
    }
}
