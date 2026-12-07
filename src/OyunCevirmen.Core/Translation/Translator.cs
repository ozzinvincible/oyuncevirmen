using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.Core.Translation;

/// <summary>Çevirmene giden bilgi: oyun, oyunun anlatımı, terim sözlüğü, diller.</summary>
public sealed record TranslationContext(
    string GameName,
    string GameContext,
    IReadOnlyList<GlossaryEntry> Glossary,
    string SourceLanguage = "en",
    string TargetLanguage = "tr")
{
    public static TranslationContext Default { get; } = new("", "", Array.Empty<GlossaryEntry>());
}

/// <summary>Motorların ihtiyaç duyduğu çözülmüş (şifresi açılmış) ayarlar.</summary>
public sealed record TranslatorOptions
{
    public string GeminiApiKey { get; init; } = "";
    public string GeminiModel { get; init; } = "gemini-2.5-flash";
    public int GeminiMinIntervalMs { get; init; } = 1000;
    public string OllamaUrl { get; init; } = "http://localhost:11434";
    public string OllamaModel { get; init; } = "gemma3:12b";
    public string OpenAiUrl { get; init; } = "http://localhost:1234/v1";
    public string OpenAiModel { get; init; } = "";
    public string OpenAiKey { get; init; } = "";
    public string MyMemoryEmail { get; init; } = "";
}

public interface ITranslator
{
    EngineKind Kind { get; }
    string DisplayName { get; }

    /// <summary>Motor kullanılabilir mi (anahtar girilmiş, adres var...). Ağ denetimi yapmaz.</summary>
    bool IsConfigured { get; }

    /// <summary>Metinleri sırayla çevirir; dönen liste girdiyle aynı uzunluktadır.</summary>
    Task<IReadOnlyList<string>> TranslateAsync(IReadOnlyList<string> texts, TranslationContext context, CancellationToken ct);
}

public enum TranslatorFailure { Other, Network, Auth, Quota, NotConfigured, BadResponse }

public sealed class TranslatorException : Exception
{
    public TranslatorFailure Failure { get; }

    public TranslatorException(TranslatorFailure failure, string message, Exception? inner = null) : base(message, inner)
    {
        Failure = failure;
    }
}

public static class Http
{
    /// <summary>Uygulama boyunca tek bağlantı havuzu.</summary>
    public static readonly HttpClient Client = Create();

    private static HttpClient Create()
    {
        var c = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        {
            Timeout = TimeSpan.FromSeconds(60),
        };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("OyunCevirmen/1.0");
        return c;
    }

    public static TranslatorFailure Classify(System.Net.HttpStatusCode code) => (int)code switch
    {
        401 or 403 => TranslatorFailure.Auth,
        429 => TranslatorFailure.Quota,
        _ => TranslatorFailure.Other,
    };
}
