using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Microsoft.ML.Tokenizers;
using OyunCevirmen.App.Native;
using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Translation;

namespace OyunCevirmen.App.Translation;

/// <summary>
/// İnternetsiz, ekran kartında çalışan İngilizce→Türkçe çeviri: Helsinki-NLP OPUS-MT tc-big en-tr (CC-BY-4.0),
/// ONNX Runtime + DirectML. Model bir kez indirilir (~590 MB), sonra her şey bilgisayarda olur.
/// </summary>
public sealed class MarianTranslator : ITranslator, IDisposable
{
    private const string Repo = "https://huggingface.co/onnx-community/opus-mt-tc-big-en-tr/resolve/main/";
    private const string EncoderFile = "encoder_model_fp16.onnx";
    private const string DecoderFile = "decoder_model_fp16.onnx";
    private const int MaxSourceTokens = 200;
    private const int MaxBatch = 16;

    /// <summary>(dosya, adres, en az boyut)</summary>
    private static readonly (string File, string Url, long MinSize)[] Files =
    [
        ("source.spm", Repo + "source.spm", 500_000),
        ("vocab.json", Repo + "vocab.json", 1_000_000),
        ("config.json", Repo + "config.json", 500),
        (EncoderFile, Repo + "onnx/" + EncoderFile, 250_000_000),
        (DecoderFile, Repo + "onnx/" + DecoderFile, 300_000_000),
    ];

    public static string ModelDirectory => Path.Combine(SettingsStore.DataDirectory, "modeller", "opus-mt-en-tr");
    public static long DownloadSize => 592_000_000;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private InferenceSession? _encoder, _decoder, _decoderStatic;
    private SentencePieceTokenizer? _tokenizer;
    private Dictionary<string, int> _vocab = new();
    private string[] _pieces = [];
    private int _eos = 43741, _pad = 57059, _unk = 52508;
    private string _device = "";
    private bool _gpu;
    private bool _nextTokenOutput;

    public EngineKind Kind => EngineKind.LocalGpu;
    public string DisplayName => _device.Length > 0 ? $"Yerel çeviri ({_device})" : "Yerel çeviri (ekran kartı)";
    public bool IsConfigured => ModelsPresent();
    public bool IsLoaded => _decoder is not null;
    public bool UsingGpu => _gpu;
    /// <summary>Çözücü yalnızca son parçayı döndürecek biçimde yüklendi (hızlı yol).</summary>
    public bool FastDecoder => _nextTokenOutput;
    /// <summary>Tek cümleler için sabit boyutlu (tek parça derlenmiş) çözücü yüklü.</summary>
    public bool StaticDecoder => _decoderStatic is not null;

    public static bool ModelsPresent() =>
        Files.All(f => File.Exists(Path.Combine(ModelDirectory, f.File)) && new FileInfo(Path.Combine(ModelDirectory, f.File)).Length >= f.MinSize);

    /// <summary>Eksik dosyaları indirir; yüzde ilerleme bildirir. Yarım kalan indirme baştan alınmaz, eksik dosyadan sürer.</summary>
    public static async Task DownloadAsync(IProgress<(string Text, double Fraction)> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(ModelDirectory);
        long total = Files.Sum(f => f.MinSize), done = 0;
        foreach (var (file, url, minSize) in Files)
        {
            var path = Path.Combine(ModelDirectory, file);
            if (File.Exists(path) && new FileInfo(path).Length >= minSize) { done += minSize; continue; }
            using var res = await Http.Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            res.EnsureSuccessStatusCode();
            var size = res.Content.Headers.ContentLength ?? minSize;
            await using (var src = await res.Content.ReadAsStreamAsync(ct))
            await using (var dst = File.Create(path + ".tmp"))
            {
                var buf = new byte[1 << 20];
                long got = 0;
                int n;
                var last = DateTime.MinValue;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    got += n;
                    if ((DateTime.UtcNow - last).TotalMilliseconds > 250)
                    {
                        last = DateTime.UtcNow;
                        var frac = Math.Min(1, (done + Math.Min(got, minSize)) / (double)total);
                        progress.Report(($"İndiriliyor: {file} ({got / 1048576.0:0} / {size / 1048576.0:0} MB)", frac));
                    }
                }
                if (got < minSize) throw new InvalidDataException($"{file} eksik indi ({got:N0} bayt).");
            }
            File.Move(path + ".tmp", path, overwrite: true);
            done += minSize;
        }
        progress.Report(("Yerel çeviri modeli hazır.", 1));
    }

    /// <summary>Modeli belleğe (ekran kartına) yükler. İlk çeviriden önce çağrılırsa ilk çeviri beklemez.</summary>
    public Task WarmUpAsync() => Task.Run(async () =>
    {
        await _gate.WaitAsync();
        try { EnsureLoaded(); }
        finally { _gate.Release(); }
    });

    private void EnsureLoaded()
    {
        if (_decoder is not null) return;
        if (!ModelsPresent())
            throw new TranslatorException(TranslatorFailure.NotConfigured, "Yerel çeviri modeli indirilmemiş (Ayarlar › Çeviri > Yerel çeviri > Modeli indir).");

        using (var spm = File.OpenRead(Path.Combine(ModelDirectory, "source.spm")))
            _tokenizer = SentencePieceTokenizer.Create(spm, false, false);
        _vocab = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(Path.Combine(ModelDirectory, "vocab.json")))
                 ?? throw new InvalidDataException("vocab.json okunamadı.");
        _pieces = new string[_vocab.Values.Max() + 1];
        foreach (var (piece, id) in _vocab) _pieces[id] = piece;
        try
        {
            using var cfg = JsonDocument.Parse(File.ReadAllText(Path.Combine(ModelDirectory, "config.json")));
            var r = cfg.RootElement;
            if (r.TryGetProperty("eos_token_id", out var e)) _eos = e.GetInt32();
            if (r.TryGetProperty("pad_token_id", out var p)) _pad = p.GetInt32();
        }
        catch { /* varsayılanlar bu model için doğru */ }
        if (_vocab.TryGetValue("<unk>", out var unk)) _unk = unk;

        var gpu = GpuAdapters.Best();
        try
        {
            _encoder = new InferenceSession(Path.Combine(ModelDirectory, EncoderFile), Options(gpu?.Index ?? 0));
            LoadDecoders(gpu?.Index ?? 0);
            _gpu = true;
            _device = gpu?.Name.Replace("NVIDIA GeForce ", "").Trim() ?? "ekran kartı";
        }
        catch (Exception e)
        {
            _encoder?.Dispose();
            _decoder?.Dispose();
            _decoderStatic?.Dispose();
            _encoder = _decoder = _decoderStatic = null;
            Services.Log.Error("Yerel çeviri DirectML", e);
            throw new TranslatorException(TranslatorFailure.NotConfigured, "Yerel çeviri ekran kartında başlatılamadı: " + e.Message, e);
        }
        Services.Log.Info($"Yerel çeviri modeli yüklendi: {gpu?.Name ?? "varsayılan kart"} (DirectML {gpu?.Index ?? 0}, hızlı çözücü: {(_nextTokenOutput ? "açık" : "kapalı")}, sabit boyutlu çözücü: {(_decoderStatic is not null ? "açık" : "kapalı")}).");
    }

    private const string NextTokenOutput = "oc_next_token";
    private const string PositionInput = "oc_position";
    /// <summary>Sabit boyutlu çözücünün kaynak ve çıktı uzunluğu (parça). Daha uzun cümleler değişken boyutlu yoldan gider.</summary>
    private const int StaticLen = 64;

    /// <summary>Tanılama: kodlayıcı/çözücü süreleri (Stopwatch tıkı) ve adım sayısı.</summary>
    public static class Diag { public static long Encoder, Decoder, Steps; }

    /// <summary>
    /// Çözücüleri yükler. Model belleğe alınırken çizgesine üç düğüm eklenir: istenen konumun puanları (Gather) → float
    /// (Cast) → en olası parça (ArgMax). Böylece her adımda ekran kartından tüm konumların tüm sözcük puanları
    /// (konum × ~58 bin) yerine parti başına tek bir sayı gelir. Diskteki dosyaya dokunulmaz.
    ///
    /// İkinci çözücü tek cümle için girdi boyutları sabitlenmiş halidir (parti 1, {StaticLen} parça). DirectML boyutlar
    /// sabitken bütün modeli tek parça derler; boyutlar değişken olunca yüzlerce küçük işlemi tek tek çalıştırır ve her
    /// adım ~50 ms sürer. Sabit çözücüde adım birkaç kat kısalır (altyazı ve az yazılı ekranlar bundan geçer).
    /// Ek ya da sabit çözücü kurulamazsa (beklenmeyen model, yetersiz bellek) eski yola dönülür.
    /// </summary>
    private void LoadDecoders(int device)
    {
        var path = Path.Combine(ModelDirectory, DecoderFile);
        byte[]? bytes = null;
        try
        {
            var suffix = OnnxPatch.NextTokenSuffix("logits", NextTokenOutput, PositionInput);
            using (var fs = File.OpenRead(path))
            {
                bytes = new byte[fs.Length + suffix.Length];
                fs.ReadExactly(bytes, 0, (int)fs.Length);
            }
            suffix.CopyTo(bytes, bytes.Length - suffix.Length);
        }
        catch (Exception e)
        {
            Services.Log.Error("Yerel çeviri çözücü eki", e);
            bytes = null;
        }

        _decoder = bytes is null ? null : TryCreate(bytes, Options(device), "hızlı çözücü");
        _nextTokenOutput = _decoder is not null;
        _decoder ??= new InferenceSession(path, Options(device));
        if (!_nextTokenOutput || bytes is null) return;

        // Sabit boyutlu çözücü: değişken boyut adlarını (batch_size, encoder_/decoder_sequence_length) sabitle.
        var fixedDims = new Dictionary<string, long>();
        foreach (var meta in _decoder.InputMetadata.Values)
            foreach (var d in meta.SymbolicDimensions.Where(d => d.Length > 0))
                fixedDims[d] = d.Contains("batch") ? 1 : StaticLen;
        if (fixedDims.Count != 3) return;
        var o = Options(device);
        foreach (var (k, v) in fixedDims) o.AddFreeDimensionOverrideByName(k, v);
        _decoderStatic = TryCreate(bytes, o, "sabit boyutlu çözücü");
    }

    private static InferenceSession? TryCreate(byte[] model, SessionOptions options, string what)
    {
        try
        {
            var session = new InferenceSession(model, options);
            if (session.OutputNames.Contains(NextTokenOutput) && session.InputNames.Contains(PositionInput)) return session;
            session.Dispose();
            Services.Log.Info($"Yerel çeviri: {what} beklenen çıktıyı vermedi, eski yol kullanılıyor.");
        }
        catch (Exception e)
        {
            Services.Log.Error($"Yerel çeviri {what}", e);
        }
        return null;
    }

    private static SessionOptions Options(int device)
    {
        var o = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            EnableMemoryPattern = false,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
        };
        o.AppendExecutionProvider_DML(device);
        if (Environment.GetEnvironmentVariable("OC_ORT_PROFILE") is { Length: > 0 } prof)
        {
            o.EnableProfiling = true;
            o.ProfileOutputPathPrefix = prof;
        }
        return o;
    }

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, TranslationContext context, CancellationToken ct)
    {
        if (texts.Count == 0) return Array.Empty<string>();
        await _gate.WaitAsync(ct);
        try
        {
            return await Task.Run(() =>
            {
                EnsureLoaded();
                // Uzun paragrafları cümlelere böl: model cümle cümle daha iyi çevirir.
                var sentences = new List<string>();
                var owner = new List<int>();
                for (int i = 0; i < texts.Count; i++)
                    foreach (var s in SplitSentences(texts[i])) { sentences.Add(s); owner.Add(i); }
                var translated = TranslateSentences(sentences, ct);
                var result = new List<string>[texts.Count];
                for (int i = 0; i < texts.Count; i++) result[i] = new();
                for (int k = 0; k < sentences.Count; k++) result[owner[k]].Add(translated[k]);
                return (IReadOnlyList<string>)result.Select(r => string.Join(" ", r.Where(x => x.Length > 0))).ToList();
            }, ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    internal static IEnumerable<string> SplitSentences(string text)
    {
        var t = Regex.Replace(text ?? "", @"\s+", " ").Trim();
        if (t.Length == 0) yield break;
        foreach (var s in Regex.Split(t, @"(?<=[.!?…])\s+(?=[""'“‘(\[]?[A-Z0-9])"))
            if (s.Trim().Length > 0) yield return s.Trim();
    }

    private string[] TranslateSentences(IReadOnlyList<string> sentences, CancellationToken ct)
    {
        var output = new string[sentences.Count];
        var encoded = sentences.Select(Encode).ToArray();
        // Benzer uzunluktakiler aynı partiye girsin (dolgu az olsun).
        // Tek cümle (altyazı, tek yazı) sabit boyutlu çözücüden gider. Birden çok cümle toplu çevrilir: ölçümde
        // 2–6 cümleyi sabit çözücüyle tek tek çevirmek, değişken boyutlu tek partiden yavaştı.
        var order = Enumerable.Range(0, sentences.Count).OrderBy(i => encoded[i].Length).ToArray();
        for (int start = 0; start < order.Length; start += MaxBatch)
        {
            ct.ThrowIfCancellationRequested();
            var batch = order.Skip(start).Take(MaxBatch).ToArray();
            var results = batch.Length == 1 ? [GenerateOne(encoded[batch[0]], ct)] : Generate(batch.Select(i => encoded[i]).ToArray(), ct);
            for (int j = 0; j < batch.Length; j++) output[batch[j]] = results[j];
        }
        return output;
    }

    private string GenerateOne(long[] source, CancellationToken ct) =>
        (_decoderStatic is not null && source.Length <= StaticLen ? GenerateStatic(source, ct) : null) ?? Generate([source], ct)[0];

    /// <summary>
    /// Tek cümleyi sabit boyutlu çözücüyle çevirir: kaynak ve çözücü girdisi {StaticLen} parçaya dolgulanır, her adımda
    /// istenen konumun en olası parçası okunur. Çeviri bu uzunluğa sığmazsa null döner (değişken boyutlu yola gidilir).
    /// </summary>
    private string? GenerateStatic(long[] source, CancellationToken ct)
    {
        const int L = StaticLen;
        var ids = new long[L];
        var mask = new long[L];
        for (int j = 0; j < L; j++)
        {
            bool real = j < source.Length;
            ids[j] = real ? source[j] : _pad;
            mask[j] = real ? 1 : 0;
        }
        using var idsValue = OrtValue.CreateTensorValueFromMemory(ids, [1, L]);
        using var maskValue = OrtValue.CreateTensorValueFromMemory(mask, [1, L]);
        using var run = new RunOptions();
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        using var encOut = _encoder!.Run(run, ["input_ids", "attention_mask"], [idsValue, maskValue], _encoder.OutputNames);
        Diag.Encoder += System.Diagnostics.Stopwatch.GetTimestamp() - t0;

        // Dizilerin belleği OrtValue'ya sabitlenir: her adımda dizi güncellenir, çalıştırırken güncel hali okunur.
        var dec = new long[L];
        Array.Fill(dec, _pad); // Marian'da başlangıç simgesi = dolgu
        var pos = new long[1];
        using var decValue = OrtValue.CreateTensorValueFromMemory(dec, [1, L]);
        using var posValue = OrtValue.CreateTensorValueFromMemory(pos, Array.Empty<long>());
        var session = _decoderStatic!;
        var names = session.InputNames;
        var values = names.Select(name => DecoderValue(name, decValue, maskValue, encOut[0], posValue)).ToArray();
        var generated = new List<long> { _pad };
        int maxLen = Math.Min(256, source.Length * 2 + 10);
        for (int step = 0; step < maxLen; step++)
        {
            ct.ThrowIfCancellationRequested();
            int t = step + 1;
            if (t > L) return null;
            pos[0] = t - 1;
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            int best;
            using (var outs = session.Run(run, names, values, [NextTokenOutput]))
                best = (int)outs[0].GetTensorDataAsSpan<long>()[0];
            if (best == _pad) best = ArgMaxRerun(session, names, values, run, 0, t - 1);
            Diag.Decoder += System.Diagnostics.Stopwatch.GetTimestamp() - t1;
            Diag.Steps++;
            generated.Add(best);
            if (best == _eos) break;
            if (t < L) dec[t] = best;
        }
        return Decode(generated);
    }

    private static OrtValue DecoderValue(string name, OrtValue dec, OrtValue mask, OrtValue hidden, OrtValue position) => name switch
    {
        "input_ids" => dec,
        "encoder_attention_mask" => mask,
        "encoder_hidden_states" => hidden,
        PositionInput => position,
        _ => throw new InvalidDataException("Beklenmeyen çözücü girdisi: " + name),
    };

    /// <summary>
    /// Ekran kartındaki ArgMax dolgu parçasını seçtiyse (eski yol dolguyu hiç seçmez) aynı adım tüm puanlarla yeniden
    /// çalıştırılır ve dolgu dışındaki en iyi parça alınır. Çok seyrek olur.
    /// </summary>
    private int ArgMaxRerun(InferenceSession session, IReadOnlyCollection<string> names, IReadOnlyCollection<OrtValue> values, RunOptions run, int row, int position)
    {
        using var outs = session.Run(run, names, values, ["logits"]);
        return ArgMaxAt(outs[0], row, position);
    }

    private int ArgMaxAt(OrtValue logits, int row, int position)
    {
        var info = logits.GetTensorTypeAndShape();
        int t = (int)info.Shape[1], vocab = (int)info.Shape[^1];
        int offset = (row * t + position) * vocab;
        return info.ElementDataType == TensorElementType.Float16
            ? ArgMax(logits.GetTensorDataAsSpan<Float16>().Slice(offset, vocab))
            : ArgMax(logits.GetTensorDataAsSpan<float>().Slice(offset, vocab));
    }

    private long[] Encode(string sentence)
    {
        var tokens = _tokenizer!.EncodeToTokens(sentence, out _);
        var ids = new List<long>(tokens.Count + 1);
        foreach (var t in tokens)
        {
            if (ids.Count >= MaxSourceTokens) break;
            ids.Add(_vocab.TryGetValue(t.Value, out var id) ? id : _unk);
        }
        ids.Add(_eos);
        return ids.ToArray();
    }

    /// <summary>Açgözlü (greedy) çözümleme: her adımda en olası parça seçilir.</summary>
    private string[] Generate(long[][] sources, CancellationToken ct)
    {
        int b = sources.Length, s = sources.Max(x => x.Length);
        var ids = new long[b * s];
        var mask = new long[b * s];
        for (int i = 0; i < b; i++)
            for (int j = 0; j < s; j++)
            {
                bool real = j < sources[i].Length;
                ids[i * s + j] = real ? sources[i][j] : _pad;
                mask[i * s + j] = real ? 1 : 0;
            }

        using var idsValue = OrtValue.CreateTensorValueFromMemory(ids, [b, s]);
        using var maskValue = OrtValue.CreateTensorValueFromMemory(mask, [b, s]);
        using var run = new RunOptions();
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        using var encOut = _encoder!.Run(run, ["input_ids", "attention_mask"], [idsValue, maskValue], _encoder.OutputNames);
        Diag.Encoder += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        var hidden = encOut[0];

        var decInputs = _decoder!.InputNames;
        var generated = new List<long>[b];
        var finished = new bool[b];
        for (int i = 0; i < b; i++) generated[i] = new List<long> { _pad }; // Marian'da başlangıç simgesi = dolgu
        int maxLen = Math.Min(256, s * 2 + 10);
        var pos = new long[1];
        using var posValue = OrtValue.CreateTensorValueFromMemory(pos, Array.Empty<long>());

        for (int step = 0; step < maxLen; step++)
        {
            ct.ThrowIfCancellationRequested();
            int t = step + 1;
            var dec = new long[b * t];
            for (int i = 0; i < b; i++)
                for (int j = 0; j < t; j++) dec[i * t + j] = j < generated[i].Count ? generated[i][j] : _pad;
            using var decValue = OrtValue.CreateTensorValueFromMemory(dec, [b, t]);
            pos[0] = t - 1;
            var values = decInputs.Select(name => DecoderValue(name, decValue, maskValue, hidden, posValue)).ToArray();
            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            using var outs = _decoder.Run(run, decInputs, values, [_nextTokenOutput ? NextTokenOutput : "logits"]);
            Diag.Decoder += System.Diagnostics.Stopwatch.GetTimestamp() - t1;
            Diag.Steps++;
            bool any = false;
            for (int i = 0; i < b; i++)
            {
                if (finished[i]) continue;
                int best = _nextTokenOutput ? (int)outs[0].GetTensorDataAsSpan<long>()[i] : ArgMaxAt(outs[0], i, t - 1);
                if (_nextTokenOutput && best == _pad) best = ArgMaxRerun(_decoder, decInputs, values, run, i, t - 1);
                generated[i].Add(best);
                if (best == _eos) finished[i] = true;
                else any = true;
            }
            if (!any || finished.All(f => f)) break;
        }
        return generated.Select(Decode).ToArray();
    }

    private int ArgMax(ReadOnlySpan<Float16> row)
    {
        int best = -1;
        float max = float.NegativeInfinity;
        for (int k = 0; k < row.Length; k++)
        {
            if (k == _pad) continue;
            float v = row[k].ToFloat();
            if (v > max) { max = v; best = k; }
        }
        return best < 0 ? _eos : best;
    }

    private int ArgMax(ReadOnlySpan<float> row)
    {
        int best = -1;
        float max = float.NegativeInfinity;
        for (int k = 0; k < row.Length; k++)
        {
            if (k == _pad) continue;
            if (row[k] > max) { max = row[k]; best = k; }
        }
        return best < 0 ? _eos : best;
    }

    private string Decode(List<long> ids)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var id in ids)
        {
            if (id == _pad || id == _eos || id == _unk || id < 0 || id >= _pieces.Length) continue;
            sb.Append(_pieces[id]);
        }
        return sb.ToString().Replace('▁', ' ').Trim();
    }

    public void Dispose()
    {
        _encoder?.Dispose();
        _decoder?.Dispose();
        _decoderStatic?.Dispose();
    }
}
