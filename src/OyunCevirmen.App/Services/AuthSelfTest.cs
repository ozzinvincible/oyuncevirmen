using System.IO;
using System.Net.Http;
using System.Text;

namespace OyunCevirmen.App.Services;

/// <summary>
/// Geliştirici denemesi: OyunCevirmen.exe --authtest http://127.0.0.1:PORT --out sonuc.txt
/// Yerel sahte bir Supabase sunucusuna karşı kayıt, giriş, Google (PKCE) dönüşü, yenileme ve çıkışı dener.
/// </summary>
public static class AuthSelfTest
{
    public static int Run(string[] args)
    {
        string Arg(string name, string def = "")
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : def;
        }
        var sb = new StringBuilder();
        int failures = 0;
        void Check(string name, bool ok, string detail = "")
        {
            sb.AppendLine($"{(ok ? "GEÇTİ " : "KALDI ")} {name}{(detail.Length > 0 ? " — " + detail : "")}");
            if (!ok) failures++;
        }
        try
        {
            RunAsync(Arg("--authtest"), Check).GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            sb.AppendLine("HATA: " + e);
            failures++;
        }
        sb.AppendLine(failures == 0 ? "SONUÇ: hepsi geçti" : $"SONUÇ: {failures} hata");
        File.WriteAllText(Arg("--out", "authtest.txt"), sb.ToString(), new UTF8Encoding(false));
        return failures == 0 ? 0 : 1;
    }

    private static async Task RunAsync(string url, Action<string, bool, string> check)
    {
        var ct = CancellationToken.None;
        var key = "test-anon-key-0123456789abcdef";
        AuthService.SessionPath = Path.Combine(Path.GetTempPath(), $"oc-authtest-{Guid.NewGuid():N}.dat");
        var auth = new AuthService(url, key);
        check("Yapılandırma algılandı", auth.Enabled && !auth.SignedIn, "");

        async Task<string?> Error(Func<Task> f)
        {
            try { await f(); return null; }
            catch (AuthException e) { return e.Message; }
        }

        var e1 = await Error(() => auth.SignUpAsync("a@b.com", "123", ct));
        check("Kısa şifre reddedilir", e1?.Contains("6 karakter") == true, e1 ?? "");

        var msg = await auth.SignUpAsync("oyuncu@ornek.com", "gizli123", ct);
        check("Kayıt olunca giriş yapılır", auth.SignedIn && auth.Session!.Email == "oyuncu@ornek.com", msg);
        check("Oturum dosyası şifreli yazıldı", File.Exists(AuthService.SessionPath) && !File.ReadAllText(AuthService.SessionPath).Contains("oyuncu"), "");

        var again = new AuthService(url, key);
        check("Yeniden açılışta oturum hatırlanır", again.SignedIn && again.Session!.Email == "oyuncu@ornek.com", "");

        var e2 = await Error(() => auth.SignUpAsync("oyuncu@ornek.com", "gizli123", ct));
        check("Aynı e-postayla ikinci kayıt", e2?.Contains("zaten bir hesap") == true, e2 ?? "");

        await auth.SignOutAsync();
        check("Çıkış yapılır", !auth.SignedIn && !File.Exists(AuthService.SessionPath), "");

        var e3 = await Error(() => auth.SignInAsync("oyuncu@ornek.com", "yanlis99", ct));
        check("Yanlış şifre", e3 == "E-posta ya da şifre hatalı.", e3 ?? "");

        await auth.SignInAsync("oyuncu@ornek.com", "gizli123", ct);
        check("Doğru şifreyle giriş", auth.SignedIn, "");
        await auth.SignOutAsync();

        await auth.SignUpAsync("kisa@ornek.com", "gizli123", ct);
        await auth.SignOutAsync();
        await auth.SignInAsync("kisa@ornek.com", "gizli123", ct);
        var oldToken = auth.Session!.AccessToken;
        var expiring = new AuthService(url, key);
        await expiring.RefreshIfNeededAsync(ct);
        check("Süresi dolan oturum yenilenir", expiring.SignedIn && expiring.Session!.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(30), oldToken);
        await expiring.SignOutAsync();

        // Google: tarayıcı yerine yönlendirmeleri izleyen bir HTTP istemcisi kullan.
        var google = new AuthService(url, key);
        string? page = null;
        google.OpenBrowser = u => _ = Task.Run(async () =>
        {
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true });
            page = await http.GetStringAsync(u);
        });
        await google.SignInWithGoogleAsync(ct);
        await Task.Delay(300);
        check("Google ile giriş (PKCE)", google.SignedIn && google.Session!.Provider == "google" && google.Session.Email == "google@ornek.com", "");
        check("Tarayıcıya başarı sayfası gösterilir", page?.Contains("Giriş tamamlandı") == true, page?.Length.ToString() ?? "sayfa yok");
        await google.SignOutAsync();

        await auth.SendPasswordResetAsync("oyuncu@ornek.com", ct);
        check("Şifre sıfırlama isteği", true, "");

        try { File.Delete(AuthService.SessionPath); } catch (IOException) { }
    }
}
