using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using OyunCevirmen.Core.Translation;

namespace OyunCevirmen.App.Services;

/// <summary>
/// Geliştiriciye öneri gönderme ve iletişim bağlantıları. Öneriler FormSubmit (formsubmit.co) üzerinden geliştiricinin
/// e-postasına gider: sunucu ya da e-posta şifresi gerekmez. FormSubmit ilk gönderide adrese bir "Activate Form"
/// e-postası yollar; geliştirici bir kez onaylayınca sonraki tüm öneriler doğrudan gelir.
/// </summary>
public static class Feedback
{
    public const string InstagramUrl = "https://www.instagram.com/degisikadam/";
    public const string DeveloperEmail = "oguzhansanligs@gmail.com";
    private const string Endpoint = "https://formsubmit.co/ajax/" + DeveloperEmail;

    public static void OpenInstagram() => SystemCheck.Open(InstagramUrl);

    /// <summary>Öneriyi gönderir. Başarısızsa nedeni anlatan bir istisna atar.</summary>
    public static async Task SendAsync(string message, string contact, string version, CancellationToken ct)
    {
        var body = new Dictionary<string, string>
        {
            ["_subject"] = "Oyun Çevirmen: yeni öneri",
            ["_template"] = "box",
            ["_captcha"] = "false",
            ["Öneri"] = message.Trim(),
            ["İletişim"] = string.IsNullOrWhiteSpace(contact) ? "(yazılmadı)" : contact.Trim(),
            ["Sürüm"] = version,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = JsonContent.Create(body) };
        request.Headers.Accept.ParseAdd("application/json");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(25));
        using var response = await Http.Client.SendAsync(request, cts.Token);
        var text = await response.Content.ReadAsStringAsync(cts.Token);
        bool success = false;
        string serverMessage = "";
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("success", out var s))
                success = s.ValueKind == JsonValueKind.True || s.ValueKind == JsonValueKind.String && s.GetString() == "true";
            if (doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String) serverMessage = m.GetString() ?? "";
        }
        catch (JsonException) { }
        if (response.IsSuccessStatusCode && success) return;
        Log.Info($"Öneri gönderilemedi: {(int)response.StatusCode} {serverMessage}");
        throw new InvalidOperationException(serverMessage.Contains("Activat", StringComparison.OrdinalIgnoreCase)
            ? "Öneri kutusu henüz etkinleştirilmedi."
            : "Sunucu öneriyi kabul etmedi.");
    }

    /// <summary>Gönderim başarısız olursa: kullanıcının e-posta uygulamasında hazır doldurulmuş bir ileti açar.</summary>
    public static void OpenMailDraft(string message, string contact, string version)
    {
        var body = message.Trim() + (string.IsNullOrWhiteSpace(contact) ? "" : "\n\nİletişim: " + contact.Trim()) + $"\n\n({version})";
        SystemCheck.Open($"mailto:{DeveloperEmail}?subject={Uri.EscapeDataString("Oyun Çevirmen önerisi")}&body={Uri.EscapeDataString(body)}");
    }
}
