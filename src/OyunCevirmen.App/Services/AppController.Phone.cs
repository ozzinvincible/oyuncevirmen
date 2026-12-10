using OyunCevirmen.App.Capture;
using OyunCevirmen.App.Overlay;
using OyunCevirmen.Core.Pipeline;
using OyunCevirmen.Core.Text;
using OyunCevirmen.Core.Translation;
using TextBox = OyunCevirmen.Core.Text.TextBox;

namespace OyunCevirmen.App.Services;

/// <summary>Telefon penceresinde gösterilen bir mesaj (yukarıdan aşağı sırayla).</summary>
public sealed record PhoneLine(string? Sender, string Source, string? Turkish);

/// <summary>Telefonda okunan bir mesaj: gönderen (varsa, çevrilmez) ve metni.</summary>
public readonly record struct PhoneMessage(string? Sender, string Text)
{
    /// <summary>
    /// Bir yazı grubunun satırlarını mesajlara böler. Kısa, noktalamasız, her sözcüğü büyük harfle başlayan satır
    /// (ör. "Jason", "Felipe, Jason, Lucia") gönderen sayılır ve yeni mesaj başlatır; ardından gelen satırlar mesajın metnidir.
    /// </summary>
    public static List<PhoneMessage> Split(IReadOnlyList<string> paragraphs)
    {
        var list = new List<PhoneMessage>();
        string? sender = null;
        var body = new List<string>();
        void Flush()
        {
            if (body.Count > 0) list.Add(new PhoneMessage(sender, string.Join(" ", body)));
            else if (sender is not null) list.Add(new PhoneMessage(sender, ""));
            sender = null;
            body.Clear();
        }
        foreach (var raw in paragraphs)
        {
            var p = raw.Trim();
            if (p.Length == 0) continue;
            // Alt alta iki mesaj tek satıra birleşmişse sonraki gönderen ("…letting me Andrea, Jason, Luci:") sondan ayrılır.
            string? tail = null;
            var m = TrailingNames.Match(p);
            if (m.Success && !IsSender(p) && m.Groups[1].Value.Trim().Length > 0) { tail = m.Groups[2].Value; p = m.Groups[1].Value.Trim(); }
            if (paragraphs.Count > 1 && IsSender(p)) { Flush(); sender = p.TrimEnd(':', ';', '.'); }
            else body.Add(p);
            if (tail is not null) { Flush(); sender = tail.TrimEnd(':', ';', '.'); }
        }
        Flush();
        return list;
    }

    /// <summary>Satır sonunda virgülle ayrılmış en az iki büyük harfli ad (grup sohbeti gönderenleri).</summary>
    private static readonly System.Text.RegularExpressions.Regex TrailingNames =
        new(@"^(.*?)\s+(\p{Lu}[\p{L}'\.]*(?:,\s*\p{Lu}[\p{L}'\.]*)+:?)$");

    public static bool IsSender(string p)
    {
        var t = p.TrimEnd(':', ';');
        if (t.Length == 0 || t.Length > 40 || t.EndsWith('.') || t.EndsWith('!') || t.EndsWith('?')) return false;
        var words = t.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || words.Length > 6) return false;
        return words.All(w => char.IsUpper(w[0]) || char.IsDigit(w[0]));
    }
}

/// <summary>
/// Oyun içi telefon çevirisi: oyundaki telefonun ekranı (ayrı seçilen alan) ayrı okunur, mesajlar çevrilir ve ayrı
/// telefon penceresinde listelenir. Altyazı çevirisinden bağımsızdır; ikisi aynı anda çalışabilir.
/// </summary>
public sealed partial class AppController
{
    private CancellationTokenSource? _phoneCts;
    private readonly Dictionary<string, string> _phoneCache = new();

    public bool PhoneRunning => _phoneCts is not null;

    private bool _phoneSelecting;

    /// <summary>Telefon alanı seçiliyor (true) / bitti (false): telefon penceresi seçicinin önünü kapatmasın diye gizlenir.</summary>
    public event Action<bool>? PhoneSelecting;

    /// <summary>Telefonda okunan mesajlar ve çevirileri değişti (UI iş parçacığında).</summary>
    public event Action<IReadOnlyList<PhoneLine>>? PhoneChanged;

    /// <summary>Telefon çevirisinin durumu değişti (açıldı, kapandı, durum yazısı). UI iş parçacığında.</summary>
    public event Action<string>? PhoneStatus;

    public void TogglePhone()
    {
        if (PhoneRunning) StopPhone();
        else StartPhone();
    }

    /// <summary>Oyundaki telefonun ekranını seçtirir; seçilince telefon çevirisi başlar.</summary>
    public async Task SelectPhoneRegionAsync()
    {
        if (_phoneSelecting) return;
        var target = ResolveTarget(out var error);
        if (target is null)
        {
            Status(error, 6);
            PhoneStatus?.Invoke(error);
            return;
        }
        Frame? background = null;
        try { background = await CaptureAsync(target); }
        catch (Exception e) { Log.Error("Telefon alanı görüntüsü", e); }

        var current = Settings.Phone.Region ?? new TextBox(0.6, 0.15, 0.85, 0.85);
        // Seçici, okunan görüntünün ekrandaki yerine açılır. PS5 görüntüsü uygulamanın içindeyse ya da chiaki/Remote Play
        // penceresi gizli, simge durumunda veya ekran dışındaysa seçici görünmez yerde açılır ve (kalıcı pencere olduğu için)
        // uygulama donmuş görünürdü: o durumda ana ekranı kaplar, alan yine okunan görüntüye göre oranlanır.
        var bounds = target.Bounds;
        if (HiddenStream(target) || bounds.Width < 320 || bounds.Height < 240 || !ScreenCapture.IsOnScreen(bounds))
            bounds = DefaultTarget().Bounds;
        Log.Info($"Telefon alanı seçiliyor: {target.Name}, seçici {bounds.Width}x{bounds.Height}");
        _phoneSelecting = true;
        PhoneSelecting?.Invoke(true);
        bool? ok;
        RegionSelectWindow win;
        try
        {
            win = new RegionSelectWindow(bounds, background, current, hideFromCapture: Overlay.ExcludedFromCapture);
            ok = win.ShowDialog();
        }
        finally
        {
            _phoneSelecting = false;
            PhoneSelecting?.Invoke(false);
        }
        if (ok == true && win.Result is { } region)
        {
            Settings.Phone.Region = region;
            SaveSettings();
            Log.Info($"Telefon alanı kaydedildi: {region.Left:0.00},{region.Top:0.00} – {region.Right:0.00},{region.Bottom:0.00}");
            Overlay.FlashRegion(region, "📱 Telefon alanı kaydedildi — mesajlar telefon penceresinde çevrilecek", 4);
            if (PhoneRunning) StopPhone();
            StartPhone();
        }
    }

    public void StartPhone()
    {
        if (PhoneRunning || !Allowed()) return;
        if (Settings.Phone.Region is null)
        {
            PhoneStatus?.Invoke("Önce oyundaki telefonun ekranını seçin.");
            return;
        }
        var cts = new CancellationTokenSource();
        _phoneCts = cts;
        Log.Info("Telefon çevirisi açıldı.");
        PhoneStatus?.Invoke("Telefon okunuyor…");
        StateChanged?.Invoke();
        _ = Task.Run(() => PhoneLoopAsync(cts.Token));
    }

    public void StopPhone()
    {
        if (_phoneCts is null) return;
        _phoneCts.Cancel();
        _phoneCts = null;
        Log.Info("Telefon çevirisi kapandı.");
        PhoneStatus?.Invoke("Durduruldu.");
        StateChanged?.Invoke();
    }

    private async Task PhoneLoopAsync(CancellationToken ct)
    {
        var scheduler = new ReadScheduler(threshold: 8, maxReuse: 4);
        string lastError = "";
        string lastShown = "";
        while (!ct.IsCancellationRequested)
        {
            var started = DateTime.UtcNow;
            try
            {
                var region = Settings.Phone.Region;
                var target = ResolveTarget(out var error);
                if (target is null || region is null)
                {
                    if (error != lastError) await _ui.InvokeAsync(() => PhoneStatus?.Invoke(error));
                    lastError = error;
                    await Task.Delay(1500, ct);
                    continue;
                }
                var frame = await CaptureAsync(target, region);
                if (scheduler.ShouldRead(frame.Signature()))
                {
                    var messages = await PhoneSourcesAsync(frame, ct);
                    var sources = messages.Select(m => m.Text).Where(t => t.Length > 0).Distinct().ToList();
                    var key = string.Join("\u0001", messages.Select(m => m.Sender + "\u0002" + m.Text));
                    if (key != lastShown)
                    {
                        lastShown = key;
                        await PublishPhoneAsync(messages);
                        List<string> missing;
                        lock (_phoneCache) missing = sources.Where(s => !_phoneCache.ContainsKey(TextMatch.Normalize(s))).ToList();
                        if (missing.Count > 0)
                        {
                            await Task.Run(() => Translation.TranslateAsync(missing, u =>
                            {
                                lock (_phoneCache) _phoneCache[TextMatch.Normalize(missing[u.Index])] = u.Translation;
                                _ = PublishPhoneAsync(messages);
                            }, TranslateMode.Normal, ct), ct);
                            if (_phoneCache.Count > 2000) lock (_phoneCache) _phoneCache.Clear();
                        }
                        await PublishPhoneAsync(messages);
                    }
                    if (lastError.Length > 0 || sources.Count == 0)
                    {
                        var msg = sources.Count == 0 ? "Telefonda yazı görünmüyor (telefon açık mı, alan doğru mu?)." : "";
                        if (msg != lastError) await _ui.InvokeAsync(() => PhoneStatus?.Invoke(msg));
                        lastError = msg;
                    }
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e)
            {
                Log.Error("Telefon çevirisi", e);
                if (e.Message != lastError) await _ui.InvokeAsync(() => PhoneStatus?.Invoke("Hata: " + e.Message));
                lastError = e.Message;
                try { await Task.Delay(1000, ct); } catch (OperationCanceledException) { break; }
            }

            var wait = TimeSpan.FromMilliseconds(700) - (DateTime.UtcNow - started);
            if (wait > TimeSpan.Zero)
            {
                try { await Task.Delay(wait, ct); } catch (OperationCanceledException) { break; }
            }
        }
    }

    /// <summary>Telefon alanının görüntüsünü okur: her yazı grubu bir mesaj (yukarıdan aşağı).</summary>
    private async Task<List<PhoneMessage>> PhoneSourcesAsync(Frame frame, CancellationToken ct)
    {
        var groups = ScreenGrouper.Group(await ReadAsync(frame, ct), int.MaxValue)
            .OrderBy(g => g.Box.Top).ThenBy(g => g.Box.Left).ToList();
        return groups.SelectMany(g => PhoneMessage.Split(g.Paragraphs))
            .Where(m => m.Sender is not null || (m.Text.Length >= 2 && m.Text.Any(char.IsLetter))).Distinct().ToList();
    }

    /// <summary>Sınama (--phonetest): bir telefon görüntüsünü bir kez okur ve çevirir.</summary>
    internal async Task<IReadOnlyList<PhoneLine>> PhoneOnceAsync(Frame frame)
    {
        var messages = await PhoneSourcesAsync(frame, CancellationToken.None);
        var texts = messages.Select(m => m.Text).Where(t => t.Length > 0).Distinct().ToList();
        var done = await Task.Run(() => Translation.TranslateAsync(texts, null, TranslateMode.Normal, CancellationToken.None));
        var map = texts.Select((t, i) => (t, done[i].Translation)).ToDictionary(x => x.t, x => x.Translation);
        return messages.Select(m => new PhoneLine(m.Sender, m.Text,
            map.TryGetValue(m.Text, out var tr) && tr != m.Text ? tr : null)).ToList();
    }

    private Task PublishPhoneAsync(IReadOnlyList<PhoneMessage> messages)
    {
        List<PhoneLine> lines;
        lock (_phoneCache)
            lines = messages.Select(m => new PhoneLine(m.Sender, m.Text,
                _phoneCache.TryGetValue(TextMatch.Normalize(m.Text), out var tr) && tr != m.Text ? tr : null)).ToList();
        return _ui.InvokeAsync(() => { if (PhoneRunning) PhoneChanged?.Invoke(lines); }).Task;
    }
}
