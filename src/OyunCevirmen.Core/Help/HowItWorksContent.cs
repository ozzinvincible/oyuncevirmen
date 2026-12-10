namespace OyunCevirmen.Core.Help;

/// <summary>"Nasıl çalışır?" penceresindeki yollar.</summary>
public enum HelpPath { Ps5, Pc, FullScreen, Dubbing }

public sealed record HelpStep(string Title, string Text);

/// <param name="Tab">Sekme yazısı.</param>
/// <param name="ActionText">Son adımdaki eylem düğmesinin yazısı.</param>
public sealed record HelpGuide(HelpPath Path, string Tab, string Heading, string Intro, IReadOnlyList<HelpStep> Steps, string ActionText);

/// <summary>Ana sayfadaki "Nasıl çalışır?" rehberinin metinleri (kısayollar ayardaki gerçek tuşlarla yazılır).</summary>
public static class HowItWorksContent
{
    public static IReadOnlyList<HelpGuide> All { get; } = Build("F10", "Ctrl+F10", "Ctrl+F9");

    public static HelpGuide For(HelpPath path) => All.First(g => g.Path == path);

    public static IReadOnlyList<HelpGuide> Build(string liveKey, string fullKey, string regionKey) =>
    [
        new(HelpPath.Ps5, "PS5'te oynuyorum", "PS5 oyununu Türkçe altyazıyla oyna",
            "Oyunu nerede oynuyorsan onu seç; adımları bir kez yaparsın, sonra tek tuşla başlar.",
            [
                new("PS5'e ikinci bir hesap ekle",
                    "TV'de oynadığın kendi hesabınla girersen altyazı çalışmaz. PS5 ana ekranında Kullanıcı Ekle'den ücretsiz ikinci bir PSN hesabı aç ve PS5'te bu hesapla bir kez oturum aç."),
                new("Sony'ye ikinci hesapla giriş yap",
                    "PS5 bölümünde \"Sony ile giriş\"e bas ve ikinci hesabın bilgilerini yaz. Şifren yalnız Sony'nin gerçek sitesine (sony.com) gider; Oyun Çevirmen görmez, saklamaz."),
                new("PS5'i bir kez eşleştir",
                    "PS5'te ikinci hesapla Ayarlar › Sistem › Uzaktan Oynatma › Aygıtı Eşle'yi aç. Ekrandaki 8 haneli kodu buraya yaz."),
                new("Altyazının çıktığı yeri seç",
                    $"Önizlemede altyazı alanını bir kez çiz ({regionKey}). Her oyun için ayrı hatırlanır."),
                new("\"PS5'te başlat\"a bas",
                    $"Görüntü gelir, çeviri kendiliğinden açılır. Türkçe altyazı seçtiğin ekranda görünür; kapatmak için {liveKey}."),
            ],
            "PS5 bölümünü aç"),
        new(HelpPath.Pc, "PC'de oynuyorum", "Bilgisayardaki oyunu Türkçe altyazıyla oyna",
            "Oyun bu bilgisayarda açıksa ekranın seçtiğin alanı okunur ve çevrilir.",
            [
                new("Oyunu aç, İngilizce altyazıyı aç",
                    "Oyun penceresi ya da tam ekran fark etmez; altyazılar ekranda görünsün."),
                new("Altyazının çıktığı yeri seç",
                    $"\"Okuma alanını seç\"e bas ({regionKey}) ve altyazı satırının çevresine bir kutu çiz."),
                new("\"PC'de başlat\"a bas",
                    $"Yeni çıkan her altyazı anında çevrilir. Kısayolu {liveKey}; oyundan çıkmadan açıp kapatabilirsin."),
                new("Türkçesi nerede görünsün, sen seç",
                    "\"Altyazı yerini ayarla\" ile Türkçe altyazıyı istediğin ekrana ya da köşeye sürükleyip bırak."),
            ],
            "PC'de başlat"),
        new(HelpPath.FullScreen, "PC tam ekran", "Bütün ekranı Türkçeye çevir",
            "Menüler, görevler, eşya açıklamaları: ekrandaki bütün İngilizce yazılar yerinde Türkçe olur.",
            [
                new("Oyunu bu bilgisayarda aç",
                    "Tam ekran çeviri yalnız bilgisayardaki oyunlarda çalışır."),
                new("\"PC tam ekran\"a bas",
                    $"Kısayolu {fullKey}. Ekran sürekli okunur; menü ya da diyalog değiştikçe yeni yazılar da çevrilir."),
                new("Kapatmak için yeniden bas",
                    $"{fullKey} ya da ana sayfadaki düğmeyle durdur. Çeviriler o an ekrandan kalkar."),
            ],
            "PC tam ekranı başlat"),
        new(HelpPath.Dubbing, "Türkçe dublaj", "Türkçe dublaj kurulumu",
            "Karakterlerin konuşmaları Türkçe seslendirilir. Ücretsiz; capiche.gg sitesi yapar, sen yalnız pencereyi seçersin.",
            [
                new("capiche.gg'de ücretsiz giriş yap",
                    "Onaylayınca capiche.gg/tr tarayıcında açılır. Google hesabınla ya da e-posta koduyla giriş yap; site seni hatırlar."),
                new("\"PS5'te başlat\"a bas",
                    "PS5 görüntüsü \"Oyun Çevirmen · PS5 görüntüsü\" adlı ayrı bir pencerede açılır (Türkçe dublajın altındaki düğmeyle de açılır). Bu pencereyi küçültme; başka pencerelerin arkasında açık kalabilir."),
                new("Sitede \"Motoru çalıştır\"a bas, PS5 görüntüsü penceresini seç",
                    "Açılan pencere listesinden \"Oyun Çevirmen · PS5 görüntüsü\" penceresini seç ve Paylaş'a bas. (Görüntü uygulama içine alınamayan bilgisayarlarda pencerenin adında chiaki geçer.)"),
                new("Çerçeveyi altyazıya getir, \"Seslendirmeyi başlat\"a bas",
                    "Oyunda İngilizce altyazıyı karakter adlarıyla aç ve sitedeki çerçeveyi altyazı satırına sürükle. Türkçe ses bilgisayarından gelir; oyunun kendi sesi için ana sayfadaki hoparlör düğmesini aç."),
            ],
            "Onayla ve capiche.gg'yi aç"),
    ];
}
