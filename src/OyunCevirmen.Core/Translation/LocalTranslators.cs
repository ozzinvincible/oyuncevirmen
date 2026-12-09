using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.Core.Translation;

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
