using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Text;

namespace OyunCevirmen.Core.Translation;

/// <summary>Yeni kurulumların varsayılan Gemini modeli. Google kapatırsa çevirmen kendiliğinden başka modele geçer.</summary>
public static class GeminiDefaults
{
    public const string Model = "gemini-3.5-flash-lite";
}

/// <summary>Gemini'nin ekran görüntüsünde bulduğu bir yazı.</summary>
public sealed record VisionItem(string Source, string Translation, TextBox Box);

/// <summary>Google Gemini API (AI Studio anahtarıyla). Metin çevirisi ve ekran görüntüsünden doğrudan okuma+çeviri.</summary>
public sealed class GeminiTranslator : ITranslator
{
    public const string BaseUrl = "https://generativelanguage.googleapis.com/v1beta";

    private readonly Func<TranslatorOptions> _options;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime _nextAllowed = DateTime.MinValue;
    private DateTime _coolDownUntil = DateTime.MinValue;
    private string? _fallbackModel;

    /// <summary>Ayarlı model kapatıldığı için başka bir modele geçildi (ayarlara yazılsın diye).</summary>
    public event Action<string>? ModelReplaced;

    /// <summary>Bilgi kaydı için (isteğe bağlı).</summary>
    public Action<string>? Log { get; set; }

    public GeminiTranslator(Func<TranslatorOptions> options, HttpClient? http = null)
    {
        _options = options;
        _http = http ?? Http.Client;
    }

    public EngineKind Kind => EngineKind.Gemini;
    public string DisplayName => "Google Gemini";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options().GeminiApiKey);

    public async Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, TranslationContext context, CancellationToken ct)
    {
        if (texts.Count == 0) return Array.Empty<string>();
        var schema = new JsonObject { ["type"] = "ARRAY", ["items"] = new JsonObject { ["type"] = "STRING" } };
        var parts = new JsonArray { new JsonObject { ["text"] = LlmPrompt.User(texts, context) } };
        var reply = await GenerateAsync(LlmPrompt.System(context), parts, schema, ct);
        return LlmPrompt.ParseArray(reply, texts.Count);
    }

    /// <summary>Ekran görüntüsündeki yazıları bulur ve çevirir; kutular kareye oranla döner.</summary>
    public async Task<IReadOnlyList<VisionItem>> TranslateImageAsync(byte[] png, TranslationContext context, CancellationToken ct)
    {
        var dst = LlmPrompt.LanguageName(context.TargetLanguage);
        var src = LlmPrompt.LanguageName(context.SourceLanguage);
        var instruction =
            $"Find every piece of readable {src} text in this video game screenshot: dialogue, subtitles, menus, objectives, " +
            $"item descriptions, notifications. Group lines that belong to the same block (one paragraph, one menu item). " +
            $"Ignore the game's logo, numbers-only HUD values and button icons. For each block return the original text, " +
            $"its {dst} translation, and box_2d = [ymin, xmin, ymax, xmax] normalized to 0-1000.";
        var schema = new JsonObject
        {
            ["type"] = "ARRAY",
            ["items"] = new JsonObject
            {
                ["type"] = "OBJECT",
                ["properties"] = new JsonObject
                {
                    ["text"] = new JsonObject { ["type"] = "STRING" },
                    ["translation"] = new JsonObject { ["type"] = "STRING" },
                    ["box_2d"] = new JsonObject { ["type"] = "ARRAY", ["items"] = new JsonObject { ["type"] = "INTEGER" } },
                },
                ["required"] = new JsonArray("text", "translation", "box_2d"),
            },
        };
        var parts = new JsonArray
        {
            new JsonObject { ["inline_data"] = new JsonObject { ["mime_type"] = "image/png", ["data"] = Convert.ToBase64String(png) } },
            new JsonObject { ["text"] = instruction },
        };
        var reply = await GenerateAsync(LlmPrompt.System(context), parts, schema, ct);
        return ParseVision(reply);
    }

    internal static IReadOnlyList<VisionItem> ParseVision(string reply)
    {
        JsonArray? arr;
        try { arr = JsonNode.Parse(reply) as JsonArray; }
        catch (JsonException e) { throw new TranslatorException(TranslatorFailure.BadResponse, "Görsel yanıt çözülemedi.", e); }
        if (arr is null) return Array.Empty<VisionItem>();
        var items = new List<VisionItem>();
        foreach (var n in arr.OfType<JsonObject>())
        {
            var text = n["text"]?.GetValue<string>() ?? "";
            var tr = n["translation"]?.GetValue<string>() ?? "";
            if (n["box_2d"] is not JsonArray b || b.Count != 4 || tr.Length == 0) continue;
            double y0 = b[0]!.GetValue<double>() / 1000, x0 = b[1]!.GetValue<double>() / 1000;
            double y1 = b[2]!.GetValue<double>() / 1000, x1 = b[3]!.GetValue<double>() / 1000;
            var box = new TextBox(Math.Min(x0, x1), Math.Min(y0, y1), Math.Max(x0, x1), Math.Max(y0, y1)).Clamp();
            if (!box.IsValid) continue;
            items.Add(new VisionItem(text, tr, box));
        }
        return items;
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken ct)
    {
        var key = _options().GeminiApiKey;
        if (string.IsNullOrWhiteSpace(key)) throw new TranslatorException(TranslatorFailure.NotConfigured, "Gemini anahtarı girilmemiş.");
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}/models?pageSize=200");
        req.Headers.Add("x-goog-api-key", key.Trim());
        using var res = await _http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new TranslatorException(Http.Classify(res.StatusCode), ErrorMessage(body, res.StatusCode));
        var models = JsonNode.Parse(body)?["models"] as JsonArray ?? new JsonArray();
        return models.OfType<JsonObject>()
            .Where(m => (m["supportedGenerationMethods"] as JsonArray)?.Any(x => x?.GetValue<string>() == "generateContent") == true)
            .Select(m => (m["name"]?.GetValue<string>() ?? "").Replace("models/", ""))
            .Where(n => n.StartsWith("gemini", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(n => n.Contains("flash"))
            .ThenByDescending(n => n)
            .ToList();
    }

    private async Task<string> GenerateAsync(string system, JsonArray parts, JsonObject schema, CancellationToken ct)
    {
        var o = _options();
        if (string.IsNullOrWhiteSpace(o.GeminiApiKey))
            throw new TranslatorException(TranslatorFailure.NotConfigured, "Gemini anahtarı girilmemiş.");
        if (DateTime.UtcNow < _coolDownUntil)
            throw new TranslatorException(TranslatorFailure.Quota, "Gemini kotası doldu, kısa bir süre bekleniyor.");

        await _gate.WaitAsync(ct);
        try
        {
            var wait = _nextAllowed - DateTime.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);

            var model = _fallbackModel ?? (string.IsNullOrWhiteSpace(o.GeminiModel) ? GeminiDefaults.Model : o.GeminiModel.Trim());
            bool switched = false;
            string? reply = null;
            foreach (var withThinking in new[] { true, false })
            {
                var body = BuildBody(system, parts, schema, model, withThinking);
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/models/{Uri.EscapeDataString(model)}:generateContent")
                {
                    Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
                };
                req.Headers.Add("x-goog-api-key", o.GeminiApiKey.Trim());
                HttpResponseMessage res;
                try { res = await _http.SendAsync(req, ct); }
                catch (HttpRequestException e) { throw new TranslatorException(TranslatorFailure.Network, "Gemini'ye bağlanılamadı: " + e.Message, e); }
                catch (TaskCanceledException e) when (!ct.IsCancellationRequested) { throw new TranslatorException(TranslatorFailure.Network, "Gemini yanıt vermedi (zaman aşımı).", e); }

                using (res)
                {
                    var text = await res.Content.ReadAsStringAsync(ct);
                    if (res.IsSuccessStatusCode)
                    {
                        reply = ExtractText(text);
                        break;
                    }
                    if ((int)res.StatusCode == 400 && withThinking && text.Contains("thinking", StringComparison.OrdinalIgnoreCase))
                        continue; // Bu model düşünme ayarını kabul etmiyor; ayarsız dene.
                    // Google eski modelleri yeni kullanıcılara kapatıyor (404 "no longer available"): çalışan bir modele geç.
                    if (!switched && IsModelGone((int)res.StatusCode, text))
                    {
                        var next = await PickReplacementAsync(model, text, ct);
                        if (next is not null)
                        {
                            Log?.Invoke($"Gemini modeli '{model}' artık kullanılamıyor; '{next}' modeline geçildi.");
                            model = next;
                            _fallbackModel = next;
                            switched = true;
                            ModelReplaced?.Invoke(next);
                            body = BuildBody(system, parts, schema, model, withThinking);
                            using var retry = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/models/{Uri.EscapeDataString(model)}:generateContent")
                            {
                                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
                            };
                            retry.Headers.Add("x-goog-api-key", o.GeminiApiKey.Trim());
                            HttpResponseMessage res2;
                            try { res2 = await _http.SendAsync(retry, ct); }
                            catch (HttpRequestException e) { throw new TranslatorException(TranslatorFailure.Network, "Gemini'ye bağlanılamadı: " + e.Message, e); }
                            catch (TaskCanceledException e) when (!ct.IsCancellationRequested) { throw new TranslatorException(TranslatorFailure.Network, "Gemini yanıt vermedi (zaman aşımı).", e); }
                            using var _ = res2;
                            text = await res2.Content.ReadAsStringAsync(ct);
                            if (res2.IsSuccessStatusCode) { reply = ExtractText(text); break; }
                            if ((int)res2.StatusCode == 400 && withThinking && text.Contains("thinking", StringComparison.OrdinalIgnoreCase)) continue;
                            throw new TranslatorException(Http.Classify(res2.StatusCode), ErrorMessage(text, res2.StatusCode));
                        }
                    }
                    var failure = Http.Classify(res.StatusCode);
                    if (failure == TranslatorFailure.Quota) _coolDownUntil = DateTime.UtcNow.AddSeconds(30);
                    if ((int)res.StatusCode == 400 && text.Contains("API key not valid", StringComparison.OrdinalIgnoreCase))
                        failure = TranslatorFailure.Auth;
                    throw new TranslatorException(failure, ErrorMessage(text, res.StatusCode));
                }
            }
            _nextAllowed = DateTime.UtcNow.AddMilliseconds(Math.Max(0, o.GeminiMinIntervalMs));
            return reply ?? throw new TranslatorException(TranslatorFailure.BadResponse, "Gemini boş yanıt verdi.");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Kullanıcı modeli elle değiştirince önceki otomatik seçim unutulsun.</summary>
    public void ResetModelChoice() => _fallbackModel = null;

    internal static bool IsModelGone(int status, string body) =>
        status == 404 || (status == 400 && (body.Contains("not found", StringComparison.OrdinalIgnoreCase)
                                            || body.Contains("no longer available", StringComparison.OrdinalIgnoreCase)
                                            || body.Contains("not supported", StringComparison.OrdinalIgnoreCase)));

    private async Task<string?> PickReplacementAsync(string failed, string errorBody, CancellationToken ct)
    {
        IReadOnlyList<string> models;
        try { models = await ListModelsAsync(ct); }
        catch { return null; }
        return PickReplacement(models, failed, errorBody);
    }

    /// <summary>Hata mesajının önerdiği model, yoksa listedeki en uygun "flash" modeli.</summary>
    internal static string? PickReplacement(IReadOnlyList<string> available, string failed, string errorBody)
    {
        var m = System.Text.RegularExpressions.Regex.Match(errorBody, @"models/(gemini-[\w.\-]+)");
        if (m.Success && !m.Groups[1].Value.Equals(failed, StringComparison.OrdinalIgnoreCase)
            && (available.Count == 0 || available.Contains(m.Groups[1].Value, StringComparer.OrdinalIgnoreCase)))
            return m.Groups[1].Value;
        static bool Usable(string n) => !new[] { "image", "tts", "audio", "live", "embedding", "robotics", "computer-use", "learnlm", "exp" }
            .Any(x => n.Contains(x, StringComparison.OrdinalIgnoreCase));
        static double Version(string n)
        {
            var v = System.Text.RegularExpressions.Regex.Match(n, @"gemini-(\d+(?:\.\d+)?)");
            return v.Success && double.TryParse(v.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0;
        }
        if (!GeminiDefaults.Model.Equals(failed, StringComparison.OrdinalIgnoreCase)
            && available.Contains(GeminiDefaults.Model, StringComparer.OrdinalIgnoreCase))
            return GeminiDefaults.Model;
        return available
            .Where(n => !n.Equals(failed, StringComparison.OrdinalIgnoreCase) && Usable(n) && n.Contains("flash", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.Contains("preview", StringComparison.OrdinalIgnoreCase))   // kararlı sürüm önce
            .ThenByDescending(n => n.Contains("lite", StringComparison.OrdinalIgnoreCase)) // çeviri için hızlı, ucuz, kotası geniş
            .ThenByDescending(Version)
            .ThenBy(n => n.Length)
            .FirstOrDefault();
    }

    private static JsonObject BuildBody(string system, JsonArray parts, JsonObject schema, string model, bool withThinking)
    {
        var gen = new JsonObject
        {
            ["temperature"] = 0.2,
            ["responseMimeType"] = "application/json",
            ["responseSchema"] = schema.DeepClone(),
        };
        if (withThinking)
        {
            var m = model.ToLowerInvariant();
            if (m.Contains("2.5-flash")) gen["thinkingConfig"] = new JsonObject { ["thinkingBudget"] = 0 };
            else if (m.Contains("gemini-3")) gen["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "minimal" }; // desteklemezse ayarsız denenir
        }
        return new JsonObject
        {
            ["system_instruction"] = new JsonObject { ["parts"] = new JsonArray { new JsonObject { ["text"] = system } } },
            ["contents"] = new JsonArray { new JsonObject { ["role"] = "user", ["parts"] = parts.DeepClone() } },
            ["generationConfig"] = gen,
            ["safetySettings"] = new JsonArray(
                new[] { "HARM_CATEGORY_HARASSMENT", "HARM_CATEGORY_HATE_SPEECH", "HARM_CATEGORY_SEXUALLY_EXPLICIT", "HARM_CATEGORY_DANGEROUS_CONTENT" }
                    .Select(c => (JsonNode)new JsonObject { ["category"] = c, ["threshold"] = "BLOCK_NONE" }).ToArray()),
        };
    }

    internal static string ExtractText(string responseJson)
    {
        var root = JsonNode.Parse(responseJson);
        var candidate = (root?["candidates"] as JsonArray)?.FirstOrDefault();
        if (candidate is null)
        {
            var reason = root?["promptFeedback"]?["blockReason"]?.GetValue<string>();
            throw new TranslatorException(TranslatorFailure.BadResponse, reason is null ? "Gemini yanıt üretmedi." : $"Gemini içeriği engelledi ({reason}).");
        }
        var parts = candidate["content"]?["parts"] as JsonArray;
        var sb = new StringBuilder();
        if (parts is not null)
            foreach (var p in parts.OfType<JsonObject>())
                if (p["thought"]?.GetValue<bool>() != true && p["text"] is JsonValue t)
                    sb.Append(t.GetValue<string>());
        if (sb.Length == 0)
        {
            var finish = candidate["finishReason"]?.GetValue<string>() ?? "?";
            throw new TranslatorException(TranslatorFailure.BadResponse, $"Gemini boş yanıt verdi ({finish}).");
        }
        return sb.ToString();
    }

    private static string ErrorMessage(string body, System.Net.HttpStatusCode code)
    {
        try
        {
            var msg = JsonNode.Parse(body)?["error"]?["message"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(msg)) return $"Gemini hatası ({(int)code}): {msg}";
        }
        catch (JsonException) { }
        return $"Gemini hatası ({(int)code}).";
    }
}
