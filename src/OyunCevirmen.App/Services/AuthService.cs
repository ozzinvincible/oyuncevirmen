using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.Services;

/// <summary>Oturum bilgisi (diskte DPAPI ile şifreli tutulur).</summary>
public sealed class AuthSession
{
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public string UserId { get; set; } = "";
    public string Email { get; set; } = "";
    public string Provider { get; set; } = "";
}

public sealed class AuthException(string message) : Exception(message);

/// <summary>
/// Supabase Auth ile e-posta/şifre kaydı ve girişi, Google ile giriş (PKCE + yerel geri dönüş adresi),
/// oturum yenileme ve çıkış. Sunucu kodu yoktur; Supabase'in herkese açık Auth uç noktaları kullanılır.
/// </summary>
public sealed class AuthService
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly string _baseUrl;
    private readonly string _anonKey;

    public AuthSession? Session { get; private set; }
    public bool Enabled { get; }
    public bool SignedIn => Session is not null;
    public event Action? Changed;
    /// <summary>Google giriş adresini açan işlem (varsayılan: sistem tarayıcısı). Testlerde değiştirilir.</summary>
    public Action<string> OpenBrowser { get; set; } = SystemCheck.Open;
    /// <summary>Oturum dosyası yolu (testlerde değiştirilir).</summary>
    internal static string SessionPath { get; set; } = Path.Combine(SettingsStore.DataDirectory, "oturum.dat");

    public AuthService() : this(AuthConfig.Url, AuthConfig.AnonKey) { }

    public AuthService(string url, string anonKey)
    {
        _baseUrl = url.TrimEnd('/');
        _anonKey = anonKey;
        Enabled = (_baseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                   _baseUrl.StartsWith("http://127.0.0.1:", StringComparison.Ordinal)) && anonKey.Length > 20;
        if (Enabled) Session = LoadSession();
    }

    // ---------------------------------------------------------------- e-posta

    /// <summary>Kayıt olur. Supabase'de e-posta doğrulaması açıksa oturum dönmez; kullanıcıya bilgi mesajı döner.</summary>
    public async Task<string> SignUpAsync(string email, string password, CancellationToken ct)
    {
        Validate(email, password);
        var body = new JsonObject { ["email"] = email.Trim(), ["password"] = password };
        var json = await PostAsync("/auth/v1/signup", body, ct);
        if (json["access_token"] is not null)
        {
            SetSession(ParseSession(json));
            return "Hesabınız oluşturuldu ve giriş yapıldı.";
        }
        return "Hesabınız oluşturuldu. E-postanıza gelen doğrulama bağlantısına tıklayıp ardından buradan giriş yapın.";
    }

    public async Task SignInAsync(string email, string password, CancellationToken ct)
    {
        Validate(email, password);
        var body = new JsonObject { ["email"] = email.Trim(), ["password"] = password };
        var json = await PostAsync("/auth/v1/token?grant_type=password", body, ct);
        SetSession(ParseSession(json));
    }

    public async Task SendPasswordResetAsync(string email, CancellationToken ct)
    {
        if (!email.Contains('@')) throw new AuthException("Geçerli bir e-posta adresi yazın.");
        await PostAsync("/auth/v1/recover", new JsonObject { ["email"] = email.Trim() }, ct);
    }

    private static void Validate(string email, string password)
    {
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@') || !email.Contains('.'))
            throw new AuthException("Geçerli bir e-posta adresi yazın.");
        if (password.Length < 6) throw new AuthException("Şifre en az 6 karakter olmalı.");
    }

    // ---------------------------------------------------------------- Google

    /// <summary>
    /// Varsayılan tarayıcıda Google giriş sayfasını açar, kullanıcı girişi bitirince tarayıcı
    /// http://127.0.0.1:{port}/giris?code=... adresine döner; kod oturumla değiştirilir.
    /// </summary>
    public async Task SignInWithGoogleAsync(CancellationToken ct)
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var redirect = $"http://127.0.0.1:{AuthConfig.LoopbackPort}/giris";

        var listener = new TcpListener(IPAddress.Loopback, AuthConfig.LoopbackPort);
        try { listener.Start(); }
        catch (SocketException) { throw new AuthException($"Yerel {AuthConfig.LoopbackPort} portu kullanımda. Uygulamayı yeniden başlatıp tekrar deneyin."); }

        try
        {
            var url = $"{_baseUrl}/auth/v1/authorize?provider=google" +
                      $"&redirect_to={Uri.EscapeDataString(redirect)}" +
                      $"&code_challenge={challenge}&code_challenge_method=s256";
            OpenBrowser(url);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            while (true)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(timeout.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new AuthException("Google girişi 5 dakika içinde tamamlanmadı.");
                }
                using (client)
                {
                    var stream = client.GetStream();
                    var request = await ReadRequestLineAsync(stream, timeout.Token);
                    // Örn: GET /giris?code=abc HTTP/1.1
                    var parts = request.Split(' ');
                    if (parts.Length < 2 || !parts[1].StartsWith("/giris", StringComparison.Ordinal))
                    {
                        await RespondAsync(stream, 404, "Bulunamadı", "");
                        continue;
                    }
                    var query = ParseQuery(parts[1]);
                    if (query.TryGetValue("error", out var err))
                    {
                        var desc = query.GetValueOrDefault("error_description", err);
                        await RespondAsync(stream, 200, "Giriş yapılamadı", desc);
                        throw new AuthException("Google girişi başarısız: " + desc);
                    }
                    if (!query.TryGetValue("code", out var code))
                    {
                        await RespondAsync(stream, 200, "Giriş yapılamadı", "Dönüş adresinde kod yok.");
                        throw new AuthException("Google girişinden kod gelmedi. Supabase'de 'Redirect URLs' ayarını kontrol edin.");
                    }
                    try
                    {
                        var body = new JsonObject { ["auth_code"] = code, ["code_verifier"] = verifier };
                        var json = await PostAsync("/auth/v1/token?grant_type=pkce", body, ct);
                        SetSession(ParseSession(json));
                        await RespondAsync(stream, 200, "Giriş tamamlandı", "Bu sekmeyi kapatıp Oyun Çevirmen'e dönebilirsiniz.");
                    }
                    catch (Exception e)
                    {
                        await RespondAsync(stream, 200, "Giriş yapılamadı", e.Message);
                        throw;
                    }
                    return;
                }
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task<string> ReadRequestLineAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[8192];
        var sb = new StringBuilder();
        while (sb.Length < 16384)
        {
            int n = await stream.ReadAsync(buffer, ct);
            if (n == 0) break;
            sb.Append(Encoding.ASCII.GetString(buffer, 0, n));
            if (sb.ToString().Contains("\r\n\r\n")) break;
        }
        var text = sb.ToString();
        int end = text.IndexOf("\r\n", StringComparison.Ordinal);
        return end < 0 ? text : text[..end];
    }

    internal static Dictionary<string, string> ParseQuery(string pathAndQuery)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        int q = pathAndQuery.IndexOf('?');
        if (q < 0) return result;
        foreach (var pair in pathAndQuery[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = pair.IndexOf('=');
            var key = Uri.UnescapeDataString((eq < 0 ? pair : pair[..eq]).Replace('+', ' '));
            var value = eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
            result[key] = value;
        }
        return result;
    }

    private static async Task RespondAsync(NetworkStream stream, int status, string title, string message)
    {
        var html = $$"""
            <!doctype html><html lang="tr"><head><meta charset="utf-8"><title>Oyun Çevirmen</title>
            <style>body{font-family:Segoe UI,sans-serif;background:#16161c;color:#eee;display:grid;place-items:center;height:100vh;margin:0}
            .k{background:#22222b;padding:32px 40px;border-radius:14px;max-width:480px;text-align:center}h1{font-size:22px;margin:0 0 10px}p{color:#bbb}</style>
            </head><body><div class="k"><h1>{{WebUtility.HtmlEncode(title)}}</h1><p>{{WebUtility.HtmlEncode(message)}}</p></div></body></html>
            """;
        var body = Encoding.UTF8.GetBytes(html);
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {(status == 200 ? "OK" : "Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\n" +
            $"Content-Length: {body.Length}\r\nConnection: close\r\nCache-Control: no-store\r\n\r\n");
        try
        {
            await stream.WriteAsync(head);
            await stream.WriteAsync(body);
            await stream.FlushAsync();
        }
        catch (IOException) { }
    }

    // ---------------------------------------------------------------- oturum

    /// <summary>
    /// Açılışta çağrılır: süresi dolmuş erişim anahtarını yeniler. İnternet yoksa kayıtlı oturum korunur
    /// (çevrimdışı kullanıcı dışarıda kalmasın); sunucu oturumu reddederse çıkış yapılır.
    /// </summary>
    public async Task RefreshIfNeededAsync(CancellationToken ct)
    {
        if (Session is null || Session.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(5)) return;
        try
        {
            var body = new JsonObject { ["refresh_token"] = Session.RefreshToken };
            var json = await PostAsync("/auth/v1/token?grant_type=refresh_token", body, ct);
            SetSession(ParseSession(json));
        }
        catch (AuthException e)
        {
            Log.Info("Oturum yenilenemedi, çıkış yapıldı: " + e.Message);
            ClearSession();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            Log.Info("Oturum yenilenemedi (bağlantı yok), kayıtlı oturum kullanılıyor.");
        }
    }

    public async Task SignOutAsync()
    {
        var s = Session;
        ClearSession();
        if (s is null) return;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, _baseUrl + "/auth/v1/logout");
            req.Headers.Add("apikey", _anonKey);
            req.Headers.Authorization = new("Bearer", s.AccessToken);
            using var _ = await _http.SendAsync(req);
        }
        catch (Exception e) { Log.Info("Çıkış isteği gönderilemedi: " + e.Message); }
    }

    private void SetSession(AuthSession s)
    {
        Session = s;
        SaveSession(s);
        Changed?.Invoke();
    }

    private void ClearSession()
    {
        Session = null;
        try { File.Delete(SessionPath); } catch (IOException) { }
        Changed?.Invoke();
    }

    internal static AuthSession ParseSession(JsonNode json)
    {
        var access = json["access_token"]?.GetValue<string>() ?? throw new AuthException("Sunucu oturum bilgisi döndürmedi.");
        long expiresIn = json["expires_in"]?.GetValue<long>() ?? 3600;
        var user = json["user"];
        return new AuthSession
        {
            AccessToken = access,
            RefreshToken = json["refresh_token"]?.GetValue<string>() ?? "",
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expiresIn),
            UserId = user?["id"]?.GetValue<string>() ?? "",
            Email = user?["email"]?.GetValue<string>() ?? "",
            Provider = user?["app_metadata"]?["provider"]?.GetValue<string>() ?? "email",
        };
    }

    private static AuthSession? LoadSession()
    {
        try
        {
            if (!File.Exists(SessionPath)) return null;
            var json = Secrets.Unprotect(File.ReadAllText(SessionPath));
            if (string.IsNullOrEmpty(json)) return null;
            var s = JsonSerializer.Deserialize<AuthSession>(json);
            return s is { AccessToken.Length: > 0 } ? s : null;
        }
        catch (Exception e)
        {
            Log.Info("Kayıtlı oturum okunamadı: " + e.Message);
            return null;
        }
    }

    private static void SaveSession(AuthSession s)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SessionPath)!);
            File.WriteAllText(SessionPath, Secrets.Protect(JsonSerializer.Serialize(s)));
        }
        catch (IOException e) { Log.Error("Oturum kaydedilemedi", e); }
    }

    // ---------------------------------------------------------------- HTTP

    private async Task<JsonNode> PostAsync(string path, JsonObject body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, _baseUrl + path)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Add("apikey", _anonKey);
        using var res = await _http.SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        JsonNode? json = null;
        try { json = text.Length > 0 ? JsonNode.Parse(text) : null; } catch (JsonException) { }
        if (res.IsSuccessStatusCode) return json ?? new JsonObject();
        throw new AuthException(ErrorMessage((int)res.StatusCode, json));
    }

    /// <summary>Supabase hata yanıtını Türkçe ve anlaşılır bir mesaja çevirir.</summary>
    internal static string ErrorMessage(int status, JsonNode? json)
    {
        string code = json?["error_code"]?.GetValue<string>() ?? json?["error"]?.GetValue<string>() ?? "";
        string msg = json?["msg"]?.GetValue<string>() ?? json?["error_description"]?.GetValue<string>()
                     ?? json?["message"]?.GetValue<string>() ?? "";
        return code switch
        {
            "invalid_credentials" or "invalid_grant" when msg.Contains("Invalid login", StringComparison.OrdinalIgnoreCase)
                => "E-posta ya da şifre hatalı.",
            "invalid_credentials" => "E-posta ya da şifre hatalı.",
            "email_not_confirmed" => "E-posta adresiniz henüz doğrulanmamış. Gelen kutunuzdaki bağlantıya tıklayın.",
            "user_already_exists" or "email_exists" => "Bu e-posta ile zaten bir hesap var. Giriş yapın ya da şifrenizi sıfırlayın.",
            "weak_password" => "Şifre çok zayıf. Daha uzun ve harf-rakam karışık bir şifre seçin.",
            "over_email_send_rate_limit" or "over_request_rate_limit" => "Çok fazla deneme yapıldı. Biraz bekleyip tekrar deneyin.",
            "signup_disabled" => "Yeni kayıtlar şu an kapalı.",
            "provider_disabled" or "validation_failed" when msg.Contains("provider", StringComparison.OrdinalIgnoreCase)
                => "Google ile giriş henüz açılmamış (Supabase'de Google sağlayıcısını etkinleştirin).",
            "flow_state_not_found" or "flow_state_expired" => "Giriş oturumu zaman aşımına uğradı. Tekrar deneyin.",
            "refresh_token_not_found" or "refresh_token_already_used" or "session_not_found" => "Oturumunuzun süresi doldu. Tekrar giriş yapın.",
            _ when status == 429 => "Çok fazla deneme yapıldı. Biraz bekleyip tekrar deneyin.",
            _ when msg.Contains("Invalid login", StringComparison.OrdinalIgnoreCase) => "E-posta ya da şifre hatalı.",
            _ => msg.Length > 0 ? msg : $"Sunucu hatası ({status}).",
        };
    }

    private static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
