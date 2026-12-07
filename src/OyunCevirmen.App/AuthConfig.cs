namespace OyunCevirmen.App;

/// <summary>
/// Hesap sistemi (kayıt, giriş, Google ile giriş) ayarları. Supabase projenizin bilgilerini buraya yazın:
/// Supabase panelinde Project Settings → API (ya da Data API) sayfasındaki "Project URL" ve "anon public" anahtarı.
/// Anon anahtar herkese açık olacak şekilde tasarlanmıştır; uygulamaya gömmek güvenlidir.
/// "service_role" anahtarını ASLA buraya yazmayın.
///
/// İki alan da boşsa hesap sistemi kapalıdır: uygulama girişsiz ve süresiz çalışır (geliştirme sürümü).
/// Adım adım kurulum: docs/rehber.html → "Hesap sistemi (Supabase)".
/// </summary>
public static class AuthConfig
{
    /// <summary>Örnek: https://abcdefghijklmnop.supabase.co</summary>
    public const string SupabaseUrl = "https://atlvhfsofxybxsrqgulj.supabase.co";

    /// <summary>Supabase "anon public" anahtarı (eyJ... ile başlar) ya da yeni "publishable" anahtar (sb_publishable_...).</summary>
    public const string SupabaseAnonKey = "sb_publishable_qt_F8WPLpAeekWT96ekbEw_NORHYBLM";

    /// <summary>Kayıt olmadan kullanılabilecek süre (dakika). Yalnızca çeviri gerçekten çalışırken sayılır.</summary>
    public const int TrialMinutes = 30;

    /// <summary>Google ile girişte tarayıcının döneceği yerel adres. Supabase → Authentication → URL Configuration →
    /// Redirect URLs listesine "http://127.0.0.1:53682/**" eklenmelidir.</summary>
    public const int LoopbackPort = 53682;

    /// <summary>Kullanılan değerler: yukarıdaki sabitler ya da GitHub iş akışının depo ayarlarından gömdükleri
    /// (Settings → Secrets and variables → Actions → Variables: SUPABASE_URL, SUPABASE_ANON_KEY).</summary>
    public static string Url => BuildInfo.Pick(SupabaseUrl, "SupabaseUrl");
    public static string AnonKey => BuildInfo.Pick(SupabaseAnonKey, "SupabaseAnonKey");

    public static bool Enabled => Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && AnonKey.Length > 20;
}
