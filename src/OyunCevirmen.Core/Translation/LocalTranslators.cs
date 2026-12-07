using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.Core.Translation;

/// <summary>
/// Ollama: yapay zekâ modellerini bilgisayarda (NVIDIA ekran kartında CUDA ile) çalıştırır. İnternetsiz ve ücretsiz.
/// </summary>
public sealed class OllamaTranslator : ITranslator
{
    private readonly Func<TranslatorOptions> _options;
    private readonly HttpClient _http;

    public OllamaTranslator(Func<TranslatorOptions> options, HttpClient? http = null)
    {
        _options = options;
        _http = http ?? Http.Client;
    }

    public EngineKind Kind => EngineKind.Ollama;
    public string DisplayName => "Ollama (yerel, ekran kartı)";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options().OllamaModel) && !string.IsNullOrWhiteSpace(_options().OllamaUrl);

    private string Url(string path) => _options().OllamaUrl.TrimEnd('/') + path;

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, TranslationContext context, CancellationToken ct)
    {
        if (texts.Count == 0) return Array.Empty<string>();
        var o = _options();
        var body = new JsonObject
        {
            ["model"] = o.OllamaModel.Trim(),
            ["stream"] = false,
            ["think"] = false,
            ["keep_alive"] = "30m",
            ["format"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject { ["t"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } } },
                ["required"] = new JsonArray("t"),
            },
            ["options"] = new JsonObject { ["temperature"] = 0.2, ["num_ctx"] = 4096 },
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = LlmPrompt.System(context) },
                new JsonObject { ["role"] = "user", ["content"] = LlmPrompt.User(texts, context) + "\nReply as {\"t\": [...]}." },
            },
        };
        var json = await PostAsync("/api/chat", body, ct);
        var content = JsonNode.Parse(json)?["message"]?["content"]?.GetValue<string>() ?? "";
        return LlmPrompt.ParseArray(content, texts.Count);
    }

    public async Task<bool> IsRunningAsync(CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            using var res = await _http.GetAsync(Url("/api/version"), cts.Token);
            return res.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken ct)
    {
        using var res = await _http.GetAsync(Url("/api/tags"), ct);
        res.EnsureSuccessStatusCode();
        var models = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))?["models"] as JsonArray ?? new JsonArray();
        return models.OfType<JsonObject>().Select(m => m["name"]?.GetValue<string>() ?? "").Where(n => n.Length > 0).ToList();
    }

    /// <summary>Belleğe yüklü modeller ve ne kadarının ekran kartında olduğu (0..1).</summary>
    public async Task<IReadOnlyList<(string Name, double GpuShare)>> RunningModelsAsync(CancellationToken ct)
    {
        using var res = await _http.GetAsync(Url("/api/ps"), ct);
        res.EnsureSuccessStatusCode();
        var models = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))?["models"] as JsonArray ?? new JsonArray();
        return models.OfType<JsonObject>().Select(m =>
        {
            double size = m["size"]?.GetValue<double>() ?? 0, vram = m["size_vram"]?.GetValue<double>() ?? 0;
            return (m["name"]?.GetValue<string>() ?? "", size > 0 ? vram / size : 0);
        }).ToList();
    }

    /// <summary>Modeli indirir; ilerleme (durum, 0..1) bildirilir.</summary>
    public async Task PullAsync(string model, IProgress<(string Status, double Fraction)> progress, CancellationToken ct)
    {
        var body = new JsonObject { ["model"] = model, ["stream"] = true };
        using var req = new HttpRequestMessage(HttpMethod.Post, Url("/api/pull"))
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(ct));
        string? line;
        while ((line = await reader.ReadLineAsync(ct)) is not null)
        {
            if (line.Length == 0) continue;
            var n = JsonNode.Parse(line);
            if (n?["error"] is JsonValue err) throw new InvalidOperationException(err.GetValue<string>());
            double total = n?["total"]?.GetValue<double>() ?? 0, done = n?["completed"]?.GetValue<double>() ?? 0;
            progress.Report((n?["status"]?.GetValue<string>() ?? "", total > 0 ? done / total : -1));
        }
    }

    private async Task<string> PostAsync(string path, JsonObject body, CancellationToken ct)
    {
        try
        {
            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var res = await _http.PostAsync(Url(path), content, ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
            {
                var msg = TryError(text) ?? $"HTTP {(int)res.StatusCode}";
                if (msg.Contains("not found", StringComparison.OrdinalIgnoreCase))
                    throw new TranslatorException(TranslatorFailure.NotConfigured, $"Ollama modeli bulunamadı: {_options().OllamaModel}. Ayarlardan 'Modeli indir'e basın.");
                throw new TranslatorException(TranslatorFailure.Other, "Ollama hatası: " + msg);
            }
            return text;
        }
        catch (HttpRequestException e)
        {
            throw new TranslatorException(TranslatorFailure.Network, "Ollama çalışmıyor. Ollama'yı kurup başlatın (Kurulum Rehberi).", e);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new TranslatorException(TranslatorFailure.Network, "Ollama zamanında yanıt vermedi (model ilk kez yükleniyor olabilir).", e);
        }
    }

    private static string? TryError(string text)
    {
        try { return JsonNode.Parse(text)?["error"]?.GetValue<string>(); }
        catch (JsonException) { return null; }
    }
}

/// <summary>OpenAI uyumlu sohbet uç noktası: LM Studio, llama.cpp sunucusu, vLLM, OpenRouter vb.</summary>
public sealed class OpenAiCompatibleTranslator : ITranslator
{
    private readonly Func<TranslatorOptions> _options;
    private readonly HttpClient _http;

    public OpenAiCompatibleTranslator(Func<TranslatorOptions> options, HttpClient? http = null)
    {
        _options = options;
        _http = http ?? Http.Client;
    }

    public EngineKind Kind => EngineKind.OpenAiCompatible;
    public string DisplayName => "OpenAI uyumlu sunucu";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options().OpenAiUrl);

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, TranslationContext context, CancellationToken ct)
    {
        if (texts.Count == 0) return Array.Empty<string>();
        var o = _options();
        var body = new JsonObject
        {
            ["model"] = string.IsNullOrWhiteSpace(o.OpenAiModel) ? "local-model" : o.OpenAiModel.Trim(),
            ["temperature"] = 0.2,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = LlmPrompt.System(context) },
                new JsonObject { ["role"] = "user", ["content"] = LlmPrompt.User(texts, context) },
            },
        };
        var url = o.OpenAiUrl.TrimEnd('/');
        if (!url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) url += "/chat/completions";
        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrWhiteSpace(o.OpenAiKey)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.OpenAiKey.Trim());
        HttpResponseMessage res;
        try { res = await _http.SendAsync(req, ct); }
        catch (HttpRequestException e) { throw new TranslatorException(TranslatorFailure.Network, "Sunucuya bağlanılamadı: " + e.Message, e); }
        using (res)
        {
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw new TranslatorException(Http.Classify(res.StatusCode), $"Sunucu hatası ({(int)res.StatusCode}).");
            var content = JsonNode.Parse(text)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>() ?? "";
            return LlmPrompt.ParseArray(content, texts.Count);
        }
    }
}

/// <summary>
/// Google Çeviri'nin anahtarsız, ücretsiz (resmi olmayan) uç noktası. Hızlıdır ama bağlam ve sözlük kullanamaz;
/// Google sınırı aşan istekleri bir süre engelleyebilir. Melez modda hızlı ilk çeviri için uygundur.
/// </summary>
public sealed class GoogleFreeTranslator : ITranslator
{
    private readonly HttpClient _http;

    public GoogleFreeTranslator(HttpClient? http = null)
    {
        _http = http ?? Http.Client;
    }

    public EngineKind Kind => EngineKind.GoogleFree;
    public string DisplayName => "Google Çeviri (ücretsiz)";
    public bool IsConfigured => true;

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, TranslationContext context, CancellationToken ct)
    {
        var tasks = new Task<string>[texts.Count];
        using var gate = new SemaphoreSlim(4);
        for (int i = 0; i < texts.Count; i++)
        {
            var text = texts[i];
            tasks[i] = Task.Run(async () =>
            {
                await gate.WaitAsync(ct);
                try { return await TranslateOneAsync(text, context, ct); }
                finally { gate.Release(); }
            }, ct);
        }
        return await Task.WhenAll(tasks);
    }

    private async Task<string> TranslateOneAsync(string text, TranslationContext context, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        var url = "https://translate.googleapis.com/translate_a/single?client=gtx&dt=t" +
                  $"&sl={Uri.EscapeDataString(context.SourceLanguage)}&tl={Uri.EscapeDataString(context.TargetLanguage)}" +
                  $"&q={Uri.EscapeDataString(text)}";
        HttpResponseMessage res;
        try { res = await _http.GetAsync(url, ct); }
        catch (HttpRequestException e) { throw new TranslatorException(TranslatorFailure.Network, "Google Çeviri'ye bağlanılamadı.", e); }
        using (res)
        {
            if ((int)res.StatusCode == 429)
                throw new TranslatorException(TranslatorFailure.Quota,
                    "Google ücretsiz çeviri istekleri geçici olarak engelledi. Çeviri sekmesinden MyMemory ya da Gemini seçin.");
            if (!res.IsSuccessStatusCode)
                throw new TranslatorException(Http.Classify(res.StatusCode), $"Google Çeviri hatası ({(int)res.StatusCode}).");
            return Parse(await res.Content.ReadAsStringAsync(ct));
        }
    }

    internal static string Parse(string json)
    {
        var root = JsonNode.Parse(json) as JsonArray;
        var sentences = root?[0] as JsonArray;
        if (sentences is null) throw new TranslatorException(TranslatorFailure.BadResponse, "Google Çeviri yanıtı anlaşılamadı.");
        var sb = new StringBuilder();
        foreach (var s in sentences.OfType<JsonArray>())
            if (s.Count > 0 && s[0] is JsonValue v && v.TryGetValue<string>(out var part))
                sb.Append(part);
        return sb.ToString();
    }
}

/// <summary>
/// MyMemory (translated.net) ücretsiz çeviri API'si. Anahtar gerekmez; anonim kullanımda günde ~5.000 karakter,
/// e-posta verilirse ~50.000 karakter. Tek istekte en çok 500 bayt gönderilebildiği için uzun metin cümlelere bölünür.
/// </summary>
public sealed class MyMemoryTranslator : ITranslator
{
    private const int MaxBytes = 480;
    private readonly Func<TranslatorOptions> _options;
    private readonly HttpClient _http;
    private DateTime _quotaUntil = DateTime.MinValue;

    public MyMemoryTranslator(Func<TranslatorOptions> options, HttpClient? http = null)
    {
        _options = options;
        _http = http ?? Http.Client;
    }

    public EngineKind Kind => EngineKind.MyMemory;
    public string DisplayName => "MyMemory (ücretsiz)";
    public bool IsConfigured => true;

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, TranslationContext context, CancellationToken ct)
    {
        if (DateTime.UtcNow < _quotaUntil)
            throw new TranslatorException(TranslatorFailure.Quota, "MyMemory günlük ücretsiz sınırı doldu. Gemini anahtarı ekleyin ya da yarın tekrar deneyin.");
        var tasks = new Task<string>[texts.Count];
        using var gate = new SemaphoreSlim(3);
        for (int i = 0; i < texts.Count; i++)
        {
            var text = texts[i];
            tasks[i] = Task.Run(async () =>
            {
                await gate.WaitAsync(ct);
                try { return await TranslateLongAsync(text, context, ct); }
                finally { gate.Release(); }
            }, ct);
        }
        return await Task.WhenAll(tasks);
    }

    private async Task<string> TranslateLongAsync(string text, TranslationContext context, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        var parts = new List<string>();
        foreach (var chunk in Chunks(text))
            parts.Add(await TranslateOneAsync(chunk, context, ct));
        return string.Join(" ", parts);
    }

    /// <summary>Metni 500 bayt sınırına sığan parçalara böler (önce cümle, gerekirse kelime sınırından).</summary>
    internal static IEnumerable<string> Chunks(string text)
    {
        if (Encoding.UTF8.GetByteCount(text) <= MaxBytes) { yield return text; yield break; }
        var current = new StringBuilder();
        foreach (var sentence in Text.Sentences.Split(text))
        {
            foreach (var word in sentence.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (current.Length > 0 && Encoding.UTF8.GetByteCount(current + " " + word) > MaxBytes)
                {
                    yield return current.ToString();
                    current.Clear();
                }
                if (current.Length > 0) current.Append(' ');
                current.Append(word);
            }
            if (current.Length > 0 && Text.Sentences.EndsSentence(current.ToString()) && Encoding.UTF8.GetByteCount(current.ToString()) > MaxBytes / 2)
            {
                yield return current.ToString();
                current.Clear();
            }
        }
        if (current.Length > 0) yield return current.ToString();
    }

    private async Task<string> TranslateOneAsync(string text, TranslationContext context, CancellationToken ct)
    {
        var email = _options().MyMemoryEmail.Trim();
        var url = "https://api.mymemory.translated.net/get?q=" + Uri.EscapeDataString(text) +
                  "&langpair=" + Uri.EscapeDataString($"{context.SourceLanguage}|{context.TargetLanguage}") +
                  (email.Contains('@') ? "&de=" + Uri.EscapeDataString(email) : "");
        HttpResponseMessage res;
        try { res = await _http.GetAsync(url, ct); }
        catch (HttpRequestException e) { throw new TranslatorException(TranslatorFailure.Network, "MyMemory'ye bağlanılamadı.", e); }
        using (res)
        {
            var body = await res.Content.ReadAsStringAsync(ct);
            return Parse((int)res.StatusCode, body, ref _quotaUntil);
        }
    }

    internal static string Parse(int status, string body, ref DateTime quotaUntil)
    {
        JsonNode? json = null;
        try { json = JsonNode.Parse(body); } catch (JsonException) { }
        bool quota = status == 429 || json?["quotaFinished"]?.GetValueKind() == JsonValueKind.True;
        if (quota)
        {
            quotaUntil = DateTime.UtcNow.AddHours(1);
            throw new TranslatorException(TranslatorFailure.Quota, "MyMemory günlük ücretsiz sınırı doldu. Gemini anahtarı ekleyin ya da yarın tekrar deneyin.");
        }
        int code = json?["responseStatus"]?.GetValueKind() == JsonValueKind.Number ? json["responseStatus"]!.GetValue<int>()
                 : int.TryParse(json?["responseStatus"]?.ToString(), out var c) ? c : status;
        var translated = json?["responseData"]?["translatedText"]?.GetValue<string>();
        if (code != 200 || translated is null)
        {
            var detail = json?["responseDetails"]?.ToString() ?? $"HTTP {status}";
            throw new TranslatorException(code is 401 or 403 ? TranslatorFailure.Auth : TranslatorFailure.BadResponse, "MyMemory hatası: " + detail);
        }
        return System.Net.WebUtility.HtmlDecode(translated);
    }
}
