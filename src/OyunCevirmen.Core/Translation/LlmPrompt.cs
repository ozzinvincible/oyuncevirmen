using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OyunCevirmen.Core.Translation;

/// <summary>Yapay zekâ çevirmenleri (Gemini, OpenAI uyumlu) için ortak komut ve yanıt çözümü.</summary>
public static class LlmPrompt
{
    public static string LanguageName(string code) => code.ToLowerInvariant() switch
    {
        "en" => "English",
        "tr" => "Turkish",
        "ja" => "Japanese",
        "de" => "German",
        "fr" => "French",
        "es" => "Spanish",
        "it" => "Italian",
        "ru" => "Russian",
        "pt" => "Portuguese",
        "zh" => "Chinese",
        "ko" => "Korean",
        _ => code,
    };

    public static string System(TranslationContext ctx)
    {
        var src = LanguageName(ctx.SourceLanguage);
        var dst = LanguageName(ctx.TargetLanguage);
        var sb = new StringBuilder();
        sb.AppendLine($"You are a professional video game localizer translating on-screen {src} game text into natural, fluent {dst}.");
        sb.AppendLine("The text was read from a screenshot with OCR, so it may contain small recognition errors: silently fix obvious OCR mistakes.");
        sb.AppendLine("Rules:");
        sb.AppendLine($"- Translate the meaning, not word by word. Dialogue must sound like real spoken {dst}; keep slang, jokes, insults and tone.");
        sb.AppendLine("- Keep character names, place names, brand names, button names (e.g. [E], X, R2), numbers and units unchanged.");
        sb.AppendLine("- Menu items, buttons and short UI labels: use the short, standard wording that games use in that language.");
        sb.AppendLine("- If a line is already in the target language, or is only a name/number, return it unchanged.");
        sb.AppendLine("- Never add explanations, notes, quotes or extra text. Keep line breaks inside an item.");
        if (!string.IsNullOrWhiteSpace(ctx.GameName))
            sb.AppendLine($"Game: {ctx.GameName}");
        if (!string.IsNullOrWhiteSpace(ctx.GameContext))
            sb.AppendLine($"About the game / style notes: {ctx.GameContext.Trim()}");
        var glossary = ctx.Glossary.Where(g => !string.IsNullOrWhiteSpace(g.Source)).ToList();
        if (glossary.Count > 0)
        {
            sb.AppendLine("Glossary (always use these translations; an empty translation means keep the term unchanged):");
            foreach (var g in glossary.Take(200))
                sb.AppendLine($"- {g.Source.Trim()} => {(string.IsNullOrWhiteSpace(g.Target) ? g.Source.Trim() : g.Target.Trim())}");
        }
        return sb.ToString();
    }

    /// <summary>Kullanıcı mesajı: numaralı metinler JSON dizisi olarak.</summary>
    public static string User(IReadOnlyList<string> texts, TranslationContext ctx)
    {
        var arr = new JsonArray(texts.Select(t => (JsonNode)JsonValue.Create(t)!).ToArray());
        return $"Translate each item of this JSON array into {LanguageName(ctx.TargetLanguage)}. " +
               $"Reply with only a JSON array of exactly {texts.Count} strings, in the same order.\n" +
               arr.ToJsonString(new JsonSerializerOptions { Encoder = global::System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    /// <summary>
    /// Yanıttan dize dizisini çıkarır. Model bazen diziyi bir nesneye sarar ({"t":[...]}) ya da kod bloğuna koyar.
    /// </summary>
    public static IReadOnlyList<string> ParseArray(string reply, int expected)
    {
        var text = reply.Trim();
        if (text.StartsWith("```"))
        {
            int nl = text.IndexOf('\n');
            text = nl >= 0 ? text[(nl + 1)..] : text;
            int fence = text.LastIndexOf("```", StringComparison.Ordinal);
            if (fence >= 0) text = text[..fence];
        }

        JsonNode? node = null;
        try { node = JsonNode.Parse(text); }
        catch
        {
            int a = text.IndexOf('['), b = text.LastIndexOf(']');
            if (a >= 0 && b > a)
            {
                try { node = JsonNode.Parse(text[a..(b + 1)]); } catch { node = null; }
            }
        }

        JsonArray? array = node as JsonArray;
        if (array is null && node is JsonObject obj)
            array = obj.Select(kv => kv.Value).OfType<JsonArray>().FirstOrDefault();

        if (array is null)
        {
            if (expected == 1 && text.Length > 0 && !text.StartsWith('{')) return new[] { text.Trim('"') };
            throw new TranslatorException(TranslatorFailure.BadResponse, "Yanıt JSON dizisi değil.");
        }

        var result = array.Select(n => n switch
        {
            JsonValue v when v.TryGetValue<string>(out var s) => s,
            JsonObject o => o.Select(kv => kv.Value).OfType<JsonValue>().Select(v => v.ToString()).LastOrDefault() ?? "",
            null => "",
            _ => n.ToString(),
        }).ToList();

        if (result.Count != expected)
            throw new TranslatorException(TranslatorFailure.BadResponse, $"Yanıtta {expected} yerine {result.Count} çeviri var.");
        return result;
    }
}
