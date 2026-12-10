using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Models.Messages;

namespace YamaUretici;

/// <summary>Bir yapay zekâ isteğinin yanıtı ve harcanan jetonlar.</summary>
internal sealed record MotorYaniti(string Metin, long Girdi, long Cikti, long OnbellekOkunan, long OnbellekYazilan);

/// <summary>Çeviri/denetim motoru: sabit sistem istemi + parça isteği → JSON metni.</summary>
internal interface IMotor
{
    string Ad { get; }
    string Model { get; }
    Task<MotorYaniti> SorAsync(string sistem, string kullanici, string efor, CancellationToken ct);
}

internal static class Motorlar
{
    public const string GeminiVarsayilan = "gemini-flash-latest";
    public const string ClaudeVarsayilan = "claude-haiku-5-5";

    /// <summary>Anahtarlar yalnız ortam değişkeninden okunur; hiçbir yere yazılmaz.</summary>
    public static IMotor Olustur(string ad, string? model) => ad.ToLowerInvariant() switch
    {
        "sahte" => new SahteMotor(),
        "gemini" => new GeminiMotor(
            Environment.GetEnvironmentVariable("GEMINI_API_KEY") is { Length: > 0 } k ? k
                : throw new KullaniciHatasi("GEMINI_API_KEY ortam değişkeni tanımlı değil."),
            model ?? GeminiVarsayilan),
        "claude" or "anthropic" => new ClaudeMotor(model ?? ClaudeVarsayilan),
        _ => throw new KullaniciHatasi($"Bilinmeyen motor: {ad} (gemini | claude | sahte)"),
    };
}

/// <summary>
/// Ücretli API çağırmayan deneme motoru: çeviride "[TR] " + İngilizce, denetimde her satıra "tamam" döndürür.
/// İstek gövdesindeki JSON'u okur; böylece istem/yanıt işleme yolu gerçek motorlarla aynıdır.
/// </summary>
internal sealed class SahteMotor : IMotor
{
    public string Ad => "sahte";
    public string Model => "sahte";
    public int IstekSayisi { get; private set; }

    public Task<MotorYaniti> SorAsync(string sistem, string kullanici, string efor, CancellationToken ct)
    {
        IstekSayisi++;
        var istek = JsonNode.Parse(kullanici)!.AsObject();
        var satirlar = istek["satirlar"]!.AsArray();
        var gorev = istek["gorev"]!.GetValue<string>();
        var dizi = new JsonArray();
        foreach (var s in satirlar)
        {
            var i = s!["i"]!.GetValue<int>();
            dizi.Add(gorev == "cevir"
                ? new JsonObject { ["i"] = i, ["tr"] = "[TR] " + s["en"]!.GetValue<string>() }
                : new JsonObject { ["i"] = i, ["durum"] = "tamam" });
        }
        var yanit = new JsonObject { [gorev == "cevir" ? "ceviriler" : "sonuclar"] = dizi };
        return Task.FromResult(new MotorYaniti(yanit.ToJsonString(Calisma.Json), sistem.Length / 4 + kullanici.Length / 4, 0, 0, 0));
    }
}

/// <summary>Google Gemini (generateContent). Anahtar x-goog-api-key başlığıyla gider (adreste görünmez).</summary>
internal sealed class GeminiMotor(string anahtar, string model) : IMotor
{
    private const string Taban = "https://generativelanguage.googleapis.com/v1beta/models/";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };
    private static readonly int[] Beklemeler = [10, 30, 60, 120];

    public string Ad => "gemini";
    public string Model => model;

    public async Task<MotorYaniti> SorAsync(string sistem, string kullanici, string efor, CancellationToken ct)
    {
        var govde = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = sistem }) },
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = kullanici }),
            }),
            ["generationConfig"] = new JsonObject { ["temperature"] = 0.3, ["responseMimeType"] = "application/json" },
        }.ToJsonString();

        for (int deneme = 0; ; deneme++)
        {
            using var istek = new HttpRequestMessage(HttpMethod.Post, Taban + Uri.EscapeDataString(model) + ":generateContent")
            {
                Content = new StringContent(govde, Encoding.UTF8, "application/json"),
            };
            istek.Headers.Add("x-goog-api-key", anahtar);
            using var yanit = await Http.SendAsync(istek, ct);
            var metin = await yanit.Content.ReadAsStringAsync(ct);
            if (yanit.IsSuccessStatusCode) return Coz(metin);

            bool gecici = yanit.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.InternalServerError
                or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
            if (!gecici || deneme >= Beklemeler.Length)
                throw new MotorHatasi($"Gemini {(int)yanit.StatusCode}: {Kisalt(metin)}");
            var bekle = yanit.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(Beklemeler[deneme]);
            Console.Error.WriteLine($"  Gemini {(int)yanit.StatusCode}; {bekle.TotalSeconds:0} sn bekleyip yeniden deneniyor…");
            await Task.Delay(bekle, ct);
        }
    }

    private static MotorYaniti Coz(string json)
    {
        var kok = JsonNode.Parse(json)!;
        var parcalar = kok["candidates"]?[0]?["content"]?["parts"]?.AsArray();
        if (parcalar is null)
            throw new MotorHatasi("Gemini boş yanıt verdi (" + (kok["candidates"]?[0]?["finishReason"]?.ToString() ?? kok["promptFeedback"]?.ToJsonString() ?? "?") + ")");
        var metin = string.Concat(parcalar.Where(p => p?["thought"]?.GetValue<bool>() != true).Select(p => p?["text"]?.GetValue<string>() ?? ""));
        var u = kok["usageMetadata"];
        long Al(string ad) => u?[ad]?.GetValue<long>() ?? 0;
        return new MotorYaniti(metin, Al("promptTokenCount"), Al("candidatesTokenCount") + Al("thoughtsTokenCount"), Al("cachedContentTokenCount"), 0);
    }

    private static string Kisalt(string s) => s.Length > 300 ? s[..300] + "…" : s;
}

/// <summary>
/// Anthropic Claude (resmî C# SDK'sı). Sistem istemi (kurallar + sözlük) her parçada aynı olduğundan önbelleğe alınır;
/// sonraki parçalar onu indirimli okur. Anahtar ANTHROPIC_API_KEY'den (ya da `ant auth login` profilinden) okunur.
/// </summary>
internal sealed class ClaudeMotor(string model) : IMotor
{
    private readonly AnthropicClient _istemci = new();

    public string Ad => "claude";
    public string Model => model;

    public async Task<MotorYaniti> SorAsync(string sistem, string kullanici, string efor, CancellationToken ct)
    {
        Message yanit;
        try
        {
            yanit = await _istemci.Messages.Create(new MessageCreateParams
            {
                Model = model,
                MaxTokens = 16000,
                System = new List<TextBlockParam>
                {
                    new() { Text = sistem, CacheControl = new CacheControlEphemeral() },
                },
                OutputConfig = new OutputConfig { Effort = EforCoz(efor) },
                Messages = [new UserMessageParam { Content = kullanici }],
            }, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new MotorHatasi("Claude: " + e.Message);
        }

        var dur = yanit.StopReason?.ToString() ?? "";
        if (dur.Contains("refusal", StringComparison.OrdinalIgnoreCase)) throw new MotorHatasi("Claude isteği reddetti (refusal).");
        if (dur.Contains("max_tokens", StringComparison.OrdinalIgnoreCase)) throw new MotorHatasi("Claude yanıtı jeton sınırında kesildi.");
        var metin = string.Concat(yanit.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text));
        var u = yanit.Usage;
        return new MotorYaniti(metin, u.InputTokens, u.OutputTokens, u.CacheReadInputTokens ?? 0, u.CacheCreationInputTokens ?? 0);
    }

    private static Effort EforCoz(string efor) => efor.ToLowerInvariant() switch
    {
        "low" or "dusuk" or "düşük" => Effort.Low,
        "high" or "yuksek" or "yüksek" => Effort.High,
        "max" => Effort.Max,
        _ => Effort.Medium,
    };
}

/// <summary>Motor isteği başarısız (parça atlanır, sonraki çalıştırmada yeniden denenir).</summary>
internal sealed class MotorHatasi(string mesaj) : Exception(mesaj);
