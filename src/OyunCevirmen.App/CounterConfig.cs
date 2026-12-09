namespace OyunCevirmen.App;

/// <summary>
/// Ana ekrandaki "şu an kaç kişi kullanıyor" sayacının sunucusu: oyuncevirmen.com/api/sayac.php (site/api/sayac.php;
/// sayılar oyuncevirmen.com/yonetim panelinde). sunucu/sayac'taki Cloudflare sayacı aynı protokolü konuşur.
/// Boşsa sayaç kapalıdır ve ana ekranda görünmez.
/// </summary>
public static class CounterConfig
{
    /// <summary>Örnek: https://oyuncevirmen-sayac.hesabiniz.workers.dev</summary>
    public const string CounterUrl = "https://oyuncevirmen.com/api/sayac.php";

    /// <summary>Kullanılan adres: yukarıdaki sabit ya da derlemeye gömülen değer (GitHub depo değişkeni COUNTER_URL).</summary>
    public static string Url => BuildInfo.Pick(CounterUrl, "CounterUrl").TrimEnd('/');

    public static bool Enabled => Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Sayacın göremediği kullanıcılar (sayacı olmayan önceki dağıtımla oynayanlar; yayıncının bildirdiği sayı).
    /// Gösterilen sayı = bu sayı + sayacın saydığı kişiler. Sayaçsız sürüm kalmayınca 0 yapın.
    /// </summary>
    public const int UntrackedUsers = 150;
}
