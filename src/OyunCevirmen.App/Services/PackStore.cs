using System.IO;
using System.Net.Http;
using System.Text.Json;
using OyunCevirmen.Core.Translation;

namespace OyunCevirmen.App.Services;

/// <summary>Bir eşitlemenin sonucu (olaylara ve Hazır Yamalar sekmesine yazılır).</summary>
public sealed record PackSyncResult(bool Ok, IReadOnlyList<string> Added, IReadOnlyList<string> Updated, IReadOnlyList<string> Removed, string Message)
{
    public bool Changed => Added.Count + Updated.Count + Removed.Count > 0;
}

/// <summary>
/// Hazır yamaları GitHub'daki yama deposundan (oyuncevirmen-yamalar, "yamalar" sürümü) indirir ve güncel tutar.
/// GitHub API'si kullanılmaz: katalog ve yamalar doğrudan indirme adreslerinden okunur (sorgu sınırı yoktur).
/// İnen dosya SHA-256 ile doğrulanmadan eski yamanın yerine geçmez.
/// </summary>
public sealed class PackStore
{
    public const string BaseUrl = "https://github.com/ozzinvincible/oyuncevirmen-yamalar/releases/download/yamalar/";
    private const string RecordName = "depo.kayit"; // .json değil: yama taramasına karışmasın

    private static readonly HttpClient Http = CreateHttp();
    private readonly string _folder;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public PackStore(string folder) => _folder = folder;

    /// <summary>Son okunan katalog (kimlik → yama).</summary>
    public IReadOnlyDictionary<string, RemotePack> Remote { get; private set; } = new Dictionary<string, RemotePack>();
    public DateTime? LastCheck { get; private set; }
    public PackSyncResult? LastResult { get; private set; }
    public bool Busy => _gate.CurrentCount == 0;

    /// <summary>Bilgisayardaki yamaların sha256'sı (kimlik → sha), kayıttan; arayüzde "Güncelleme var" için.</summary>
    public IReadOnlyDictionary<string, string> LocalSha { get; private set; } = new Dictionary<string, string>();

    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("OyunCevirmen");
        return h;
    }

    private sealed record LocalRecord(string Sha256, long Size, long Ticks);

    /// <summary>Katalogu indirir, eksik ve değişen yamaları indirir, depodan kalkanları siler.</summary>
    public async Task<PackSyncResult> SyncAsync(IProgress<(string Title, int Percent)>? progress, CancellationToken ct)
    {
        if (!await _gate.WaitAsync(0, ct)) return new PackSyncResult(false, [], [], [], "Yamalar zaten denetleniyor.");
        try
        {
            Directory.CreateDirectory(_folder);
            string json;
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                cts.CancelAfter(TimeSpan.FromSeconds(20));
                json = await Http.GetStringAsync(BaseUrl + "katalog.json", cts.Token);
            }
            var remote = PackSync.ParseCatalog(json);
            if (remote.Count == 0) return Done(new PackSyncResult(false, [], [], [], "Yama listesi okunamadı."));
            Remote = remote.ToDictionary(r => r.Id);

            var record = ReadRecord();
            var local = LocalShas(record);
            var plan = PackSync.Plan(remote, local, record.Keys.ToHashSet());
            var added = new List<string>();
            var updated = new List<string>();
            var removed = new List<string>();

            foreach (var pack in plan.Download)
            {
                ct.ThrowIfCancellationRequested();
                bool existed = local.ContainsKey(pack.Id);
                var target = Path.Combine(_folder, pack.FileName);
                var temp = target + ".indiriliyor";
                try
                {
                    await DownloadAsync(pack, temp, progress, ct);
                    string sha;
                    using (var fs = File.OpenRead(temp)) sha = PackSync.Sha256Of(fs);
                    if (!string.Equals(sha, pack.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        Log.Info($"Hazır yama doğrulanamadı, atlandı: {pack.Title}");
                        continue;
                    }
                    File.Move(temp, target, overwrite: true);
                    var info = new FileInfo(target);
                    record[pack.Id] = new LocalRecord(sha, info.Length, info.LastWriteTimeUtc.Ticks);
                    local[pack.Id] = sha;
                    (existed ? updated : added).Add(pack.Title);
                }
                catch (Exception e) when (e is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
                {
                    Log.Error("Hazır yama indirilemedi: " + pack.Title, e);
                }
                finally
                {
                    try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                }
            }

            foreach (var id in plan.Delete)
            {
                try
                {
                    var path = Path.Combine(_folder, id + ".json.gz");
                    if (File.Exists(path)) File.Delete(path);
                    record.Remove(id);
                    local.Remove(id);
                    removed.Add(id);
                }
                catch (IOException) { }
            }

            WriteRecord(record);
            LocalSha = local;
            var parts = new List<string>();
            if (added.Count > 0) parts.Add("yeni: " + string.Join(", ", added));
            if (updated.Count > 0) parts.Add("güncellendi: " + string.Join(", ", updated));
            if (removed.Count > 0) parts.Add("kaldırıldı: " + removed.Count);
            var msg = parts.Count > 0 ? "Hazır yamalar " + string.Join("; ", parts) + "." : $"Hazır yamalar güncel ({remote.Count(r => !r.Pool)} oyun).";
            return Done(new PackSyncResult(true, added, updated, removed, msg));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException && !ct.IsCancellationRequested)
        {
            return Done(new PackSyncResult(false, [], [], [], "Hazır yamalar denetlenemedi (internet bağlantısı?)."));
        }
        finally { _gate.Release(); }
    }

    private PackSyncResult Done(PackSyncResult r)
    {
        LastCheck = DateTime.Now;
        LastResult = r;
        return r;
    }

    private async Task DownloadAsync(RemotePack pack, string temp, IProgress<(string, int)>? progress, CancellationToken ct)
    {
        using var res = await Http.GetAsync(BaseUrl + pack.FileName, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        long total = res.Content.Headers.ContentLength ?? pack.Size;
        await using var src = await res.Content.ReadAsStreamAsync(ct);
        await using var dst = File.Create(temp);
        var buf = new byte[81920];
        long done = 0;
        int last = -1, n;
        while ((n = await src.ReadAsync(buf, ct)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            done += n;
            int pct = total > 0 ? (int)(done * 100 / total) : 0;
            if (pct != last) { last = pct; progress?.Report((pack.Title, pct)); }
        }
    }

    /// <summary>Klasördeki yamaların sha256'sı; boyut ve değişme zamanı kayıtla aynıysa yeniden hesaplanmaz.</summary>
    private Dictionary<string, string> LocalShas(Dictionary<string, LocalRecord> record)
    {
        var map = new Dictionary<string, string>();
        foreach (var file in Directory.EnumerateFiles(_folder, "*.json.gz"))
        {
            var id = Path.GetFileName(file)[..^8];
            var info = new FileInfo(file);
            if (record.TryGetValue(id, out var r) && r.Size == info.Length && r.Ticks == info.LastWriteTimeUtc.Ticks)
            {
                map[id] = r.Sha256;
                continue;
            }
            try
            {
                using var fs = File.OpenRead(file);
                map[id] = PackSync.Sha256Of(fs);
                // Bizim indirdiğimiz dosya elle değiştirilmişse kaydı güncellenir (yine bizim sayılır).
                if (record.ContainsKey(id)) record[id] = new LocalRecord(map[id], info.Length, info.LastWriteTimeUtc.Ticks);
            }
            catch (IOException) { }
        }
        // Kayıtta olup klasörde olmayan (kullanıcı sildi) kayıttan düşer; bir sonraki eşitlemede yeniden iner.
        foreach (var id in record.Keys.Where(k => !map.ContainsKey(k)).ToList()) record.Remove(id);
        LocalSha = map;
        return map;
    }

    /// <summary>Kayıt dosyasını okumadan, yalnız arayüz için yerel sha'ları yükler.</summary>
    public void LoadLocal()
    {
        try
        {
            if (!Directory.Exists(_folder)) return;
            var record = ReadRecord();
            LocalShas(record);
        }
        catch { }
    }

    private Dictionary<string, LocalRecord> ReadRecord()
    {
        try
        {
            var path = Path.Combine(_folder, RecordName);
            if (File.Exists(path))
                return JsonSerializer.Deserialize<Dictionary<string, LocalRecord>>(File.ReadAllText(path)) ?? new();
        }
        catch { }
        return new();
    }

    private void WriteRecord(Dictionary<string, LocalRecord> record)
    {
        try { File.WriteAllText(Path.Combine(_folder, RecordName), JsonSerializer.Serialize(record)); }
        catch (IOException) { }
    }
}
