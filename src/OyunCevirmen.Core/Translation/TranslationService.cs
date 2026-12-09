using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Text;

namespace OyunCevirmen.Core.Translation;

public enum TranslationOrigin { None, Unchanged, Pack, Cache, Fast, Quality }

/// <summary>
/// Normal: melez modda hızlı ve kaliteli motor birlikte. FastOnly: yalnızca en hızlı yol (yama, önbellek, hızlı motor),
/// sürekli tam ekran çevirisinde ekran beklemesin diye. QualityOnly: yalnızca kaliteli motorla iyileştirme (ekran durunca).
/// </summary>
public enum TranslateMode { Normal, FastOnly, QualityOnly }

/// <summary>Bir metnin (o ana kadarki) çevirisi. Melez modda önce hızlı, sonra kaliteli çeviri gelir.</summary>
public readonly record struct TranslationUpdate(int Index, string Source, string Translation, TranslationOrigin Origin);

/// <summary>
/// Çeviri zinciri: hazır yama → önbellek → motor. Melez modda hızlı motor (Google/MyMemory) hemen gösterir,
/// kaliteli motor (Gemini) gelince yerine geçer. Ana motor çalışmazsa (kota, ağ, anahtar) yedek motora düşer.
/// Konuşmacı adları ("ARTHUR: ...") çevrilmez, çeviriye geri eklenir.
/// </summary>
public sealed class TranslationService
{
    private const int MaxBatch = 30;
    /// <summary>Hızlı yolda küçük parçalar: ilk satırlar bütün ekranın bitmesini beklemeden görünür.</summary>
    private const int FastBatch = 6;

    private readonly Func<AppSettings> _settings;
    private readonly IReadOnlyDictionary<EngineKind, ITranslator> _engines;
    private readonly TranslationCache _cache;

    public PackLibrary Packs { get; }

    /// <summary>Kullanıcıya gösterilecek durum ("Gemini kotası doldu, Google kullanılıyor" gibi).</summary>
    public event Action<string>? Status;

    public string LastError { get; private set; } = "";

    public TranslationService(Func<AppSettings> settings, IEnumerable<ITranslator> engines, TranslationCache cache, PackLibrary packs)
    {
        _settings = settings;
        _engines = engines.ToDictionary(e => e.Kind);
        _cache = cache;
        Packs = packs;
    }

    public ITranslator? Engine(EngineKind kind) => _engines.GetValueOrDefault(kind);

    public TranslationContext ContextFor(AppSettings s)
    {
        var p = s.ActiveProfile;
        return new TranslationContext(p.Name == "Genel" ? "" : p.Name, p.Context, p.Glossary, s.SourceLanguage, s.TargetLanguage);
    }

    /// <summary>
    /// Metinleri çevirir. <paramref name="onUpdate"/> her yeni (ara ya da son) çeviride çağrılır. Dönen liste son
    /// çevirilerdir; çevrilmeyen (değişmeyen) metinlerde kaynak döner.
    /// </summary>
    public Task<IReadOnlyList<TranslationUpdate>> TranslateAsync(
        IReadOnlyList<string> sources, Action<TranslationUpdate>? onUpdate, CancellationToken ct) =>
        TranslateAsync(sources, onUpdate, TranslateMode.Normal, ct);

    /// <summary>Çevrilecek her yazı için (yamaya bakılmadan önce) çağrılır: altyazıdan oyun tanımaya yarar.</summary>
    public Action<string>? SourceObserver { get; set; }

    public async Task<IReadOnlyList<TranslationUpdate>> TranslateAsync(
        IReadOnlyList<string> sources, Action<TranslationUpdate>? onUpdate, TranslateMode mode, CancellationToken ct)
    {
        var s = _settings();
        var ctx = ContextFor(s);
        var profile = s.ActiveProfileId;
        var results = new TranslationUpdate[sources.Count];

        // Kaynak metnin gövdesi (konuşmacısız) → onu bekleyen dizinler
        var needFast = new Dictionary<string, List<int>>();
        var needQuality = new Dictionary<string, List<int>>();
        var speakers = new string?[sources.Count];

        LastError = "";
        var (main, fast, hybrid) = PickEngines(s);
        // Melez değilse ayrı bir iyileştirme aşaması yoktur.
        if (mode == TranslateMode.QualityOnly && !hybrid) return results;

        for (int i = 0; i < sources.Count; i++)
        {
            var src = sources[i].Trim();
            results[i] = new TranslationUpdate(i, src, src, TranslationOrigin.Unchanged);
            if (!OcrCleaner.IsWords(src) || OcrCleaner.LooksLikeJunk(src)) continue;
            // Zaten Türkçe olan yazı (ör. kendi arayüzümüz, Türkçe sohbet) çevrilmez; çevirmeye kalkmak bozar.
            if (s.TargetLanguage.StartsWith("tr", StringComparison.OrdinalIgnoreCase) && LooksTurkish(src)) continue;

            // Oyun tanıma: okunan her yazı hazır yama dizininde aranır (yalnız normal ve hızlı yolda; iyileştirme turu tekrar sayılmaz).
            if (mode != TranslateMode.QualityOnly) SourceObserver?.Invoke(src);

            if (s.UsePacks && Packs.Lookup(src) is { } packed)
            {
                Publish(results, new TranslationUpdate(i, src, packed, TranslationOrigin.Pack), onUpdate);
                continue;
            }

            var (speaker, body) = Speaker.Split(src);
            speakers[i] = speaker;
            bool haveCache = _cache.TryGet(profile, body, ctx.TargetLanguage, out var cached, out var quality);
            if (haveCache && (mode != TranslateMode.QualityOnly || quality >= 1))
            {
                // Önbellekteki "çeviri" kaynağın aynısıysa (isim, yer adı) değişmemiş sayılır: üstüne kutu çizilmez.
                bool sameAsSource = TextMatch.Similarity(TextMatch.Normalize(body), TextMatch.Normalize(cached)) >= 0.9;
                Publish(results, new TranslationUpdate(i, src, Speaker.Join(speaker, cached),
                    sameAsSource ? TranslationOrigin.Unchanged : TranslationOrigin.Cache), onUpdate);
                // Hızlı çeviri önbellekteyse ve kaliteli motor varsa iyileştirme yine istenir (hızlı yolda istenmez).
                if (!hybrid || quality >= 1 || mode == TranslateMode.FastOnly) continue;
                Add(needQuality, body, i);
                continue;
            }

            switch (mode)
            {
                case TranslateMode.FastOnly:
                    // Melezde hızlı motor; değilse tek motor (yedekli) zaten ana motordur.
                    if (hybrid) Add(needFast, body, i); else Add(needQuality, body, i);
                    break;
                case TranslateMode.QualityOnly:
                    Add(needQuality, body, i);
                    break;
                default:
                    if (hybrid) Add(needFast, body, i);
                    Add(needQuality, body, i);
                    break;
            }
        }

        if (needQuality.Count == 0 && needFast.Count == 0) return results;
        if (main is null)
        {
            Report("Kullanılabilir çeviri motoru yok. Ayarlardan bir motor seçin.");
            return results;
        }

        if (mode != TranslateMode.Normal)
        {
            try
            {
                if (mode == TranslateMode.FastOnly && hybrid && fast is not null)
                    await RunAsync(fast, needFast, 0, ctx, profile, speakers, results, onUpdate, ct, PickFallback(s, fast, main.Kind), FastBatch);
                else if (mode == TranslateMode.FastOnly)
                    await RunAsync(main, needQuality, QualityOf(main), ctx, profile, speakers, results, onUpdate, ct, PickFallback(s, main), FastBatch);
                else
                    await RunAsync(main, needQuality, 1, ctx, profile, speakers, results, onUpdate, ct, fallback: null);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { /* RunAsync bildirdi; elde ne varsa döner. */ }
            return results;
        }

        Task fastTask = Task.CompletedTask;
        if (hybrid && fast is not null && needFast.Count > 0)
        {
            // Hızlı motor da düşerse (ör. MyMemory kotası) ekran boş kalmasın: yerel model ya da başka bir ücretsiz motor.
            fastTask = RunAsync(fast, needFast, 0, ctx, profile, speakers, results, onUpdate, ct, fallback: PickFallback(s, fast, main.Kind));
        }

        // Melez modda kaliteli motor başarısız olursa hızlı çeviri zaten ekrandadır; yedeğe gerek yok.
        var fallback = hybrid ? null : PickFallback(s, main);
        var qualityTask = RunAsync(main, needQuality, hybrid ? 1 : QualityOf(main), ctx, profile, speakers, results, onUpdate, ct, fallback);

        try { await Task.WhenAll(fastTask, qualityTask); }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            // Hatalar RunAsync içinde bildirildi; elde ne varsa döner.
        }
        return results;
    }

    /// <summary>Yalnızca Türkçede bulunan harflerden (ğ, ş, ı, İ) biri varsa yazı Türkçedir.</summary>
    public static bool LooksTurkish(string text) => Text.LanguageGuess.LooksTurkish(text);

    private static void Add(Dictionary<string, List<int>> map, string key, int index)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = new List<int>();
        list.Add(index);
    }

    private static int QualityOf(ITranslator t) => t.Kind is EngineKind.GoogleFree or EngineKind.MyMemory or EngineKind.LocalGpu ? 0 : 1;

    private async Task RunAsync(ITranslator engine, Dictionary<string, List<int>> work, int quality, TranslationContext ctx,
        string profile, string?[] speakers, TranslationUpdate[] results, Action<TranslationUpdate>? onUpdate,
        CancellationToken ct, ITranslator? fallback, int batchSize = MaxBatch)
    {
        var bodies = work.Keys.ToList();
        // Küçük parçalı (hızlı) yolda kısa yazılar önce ve bir arada: yerel modelde bir parçanın süresi içindeki en uzun
        // cümleyle belirlenir. Menü, isim, düğme gibi kısa yazılar böylece uzun diyaloğu beklemeden hemen görünür.
        if (batchSize < MaxBatch) bodies = bodies.OrderBy(b => b.Length).ToList();
        for (int start = 0; start < bodies.Count; start += batchSize)
        {
            var batch = bodies.Skip(start).Take(batchSize).ToList();
            IReadOnlyList<string> translated;
            var used = engine;
            try
            {
                translated = await engine.TranslateAsync(batch, ctx, ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception e) when (fallback is not null)
            {
                Report($"{engine.DisplayName}: {Message(e)} — {fallback.DisplayName} kullanılıyor.");
                try
                {
                    translated = await fallback.TranslateAsync(batch, ctx, ct);
                    used = fallback;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception e2)
                {
                    Report($"{fallback.DisplayName}: {Message(e2)}");
                    throw;
                }
            }
            catch (Exception e)
            {
                Report($"{engine.DisplayName}: {Message(e)}");
                throw;
            }

            int q = used == engine ? quality : QualityOf(used);
            var origin = q >= 1 ? TranslationOrigin.Quality : TranslationOrigin.Fast;
            for (int k = 0; k < batch.Count; k++)
            {
                var body = batch[k];
                var tr = translated[k]?.Trim() ?? "";
                if (tr.Length == 0) continue;
                // Model takılıp aynı harfi ya da sözcüğü yinelediyse ("eeeeeee…") çeviri gösterilmez, önbelleğe de yazılmaz.
                // Hata sayılmaz: canlı döngü aynı satırı her karede yeniden çevirmeye kalkmasın.
                if (OutputCheck.IsDegenerate(tr)) continue;
                _cache.Put(profile, body, ctx.TargetLanguage, tr, q);
                foreach (var i in work[body])
                {
                    var current = results[i];
                    // Kaliteli çeviri geldiyse sonradan gelen hızlı çeviri onu ezmez.
                    if (current.Origin is TranslationOrigin.Quality or TranslationOrigin.Pack && origin == TranslationOrigin.Fast) continue;
                    bool same = TextMatch.Similarity(TextMatch.Normalize(body), TextMatch.Normalize(tr)) >= 0.9;
                    var update = new TranslationUpdate(i, current.Source, Speaker.Join(speakers[i], tr), same ? TranslationOrigin.Unchanged : origin);
                    Publish(results, update, onUpdate);
                }
            }
        }
    }

    private static void Publish(TranslationUpdate[] results, TranslationUpdate update, Action<TranslationUpdate>? onUpdate)
    {
        results[update.Index] = update;
        if (update.Origin != TranslationOrigin.Unchanged) onUpdate?.Invoke(update);
    }

    /// <summary>Ana motor, hızlı motor ve melez modun gerçekten kullanılıp kullanılmayacağı.</summary>
    public (ITranslator? Main, ITranslator? Fast, bool Hybrid) PickEngines(AppSettings s)
    {
        var main = Engine(s.MainEngine);
        var fast = Engine(s.FastEngine);
        if (main is null || !main.IsConfigured)
        {
            var reason = main is null ? "" : $"{main.DisplayName} ayarlanmamış; ";
            var local = Engine(EngineKind.LocalGpu);
            main = fast is { IsConfigured: true } ? fast
                 : local is { IsConfigured: true } ? local
                 : Engine(EngineKind.MyMemory) ?? Engine(EngineKind.GoogleFree);
            if (reason.Length > 0) Notice(reason + $"{main?.DisplayName} kullanılıyor.");
            return (main, null, false);
        }
        bool hybrid = s.HybridEnabled && fast is { IsConfigured: true } && fast.Kind != main.Kind;
        return (main, hybrid ? fast : null, hybrid);
    }

    /// <summary>Asıl motor düşünce denenecek motor: hızlı motor, yerel model (kotasız, internetsiz), sonra ücretsiz motorlar.</summary>
    private ITranslator? PickFallback(AppSettings s, ITranslator main, EngineKind? alsoSkip = null)
    {
        var order = new[] { s.FastEngine, EngineKind.LocalGpu, EngineKind.MyMemory, EngineKind.GoogleFree };
        foreach (var kind in order)
        {
            if (kind == main.Kind || kind == alsoSkip) continue;
            var e = Engine(kind);
            if (e is { IsConfigured: true }) return e;
        }
        return null;
    }

    private string _lastNotice = "";

    /// <summary>Hata değil, bilgi (ör. "Gemini ayarlanmamış, yedek motor kullanılıyor"): aynı bilgi bir kez gösterilir.</summary>
    private void Notice(string message)
    {
        if (message == _lastNotice) return;
        _lastNotice = message;
        Status?.Invoke(message);
    }

    private readonly Dictionary<string, DateTime> _reported = new();

    /// <summary>Hata bildirimi. Canlı çeviride aynı hata saniyede birkaç kez oluşur: aynı mesaj 30 saniyede bir gösterilir.</summary>
    private void Report(string message)
    {
        LastError = message;
        lock (_reported)
        {
            var now = DateTime.UtcNow;
            if (_reported.TryGetValue(message, out var last) && now - last < TimeSpan.FromSeconds(30)) return;
            _reported[message] = now;
            if (_reported.Count > 50) _reported.Clear();
        }
        Status?.Invoke(message);
    }

    private static string Message(Exception e) => e is TranslatorException ? e.Message : e.GetType().Name + ": " + e.Message;
}
