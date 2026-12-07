namespace OyunCevirmen.Core.Text;

/// <summary>
/// Ekrandan okunan yazı Türkçe mi İngilizce mi? Yalnız İngilizce yazılar çevrilsin diye (Türkçe menüler, oyunun kendi
/// Türkçe yazıları, Windows ve tarayıcı yazıları dokunulmadan kalır). Sözlük gerektirmeyen kaba bir puanlama:
/// Türkçeye özgü harfler, iki dilin en sık sözcükleri, Türkçede olmayan harf ve harf çiftleri, Türkçe ekler.
/// Emin olunamayan yazı İngilizce sayılır (asıl iş çeviri, kaçırmaktansa çevirmek daha iyi).
/// </summary>
public static class LanguageGuess
{
    private const string TurkishLetters = "çÇğĞıİöÖşŞüÜ";

    private static readonly HashSet<string> Turkish = new(StringComparer.Ordinal)
    {
        // bağlaçlar, zamirler, sık sözcükler (Türkçe harfsiz yazılmış olanlar da)
        "ve", "bir", "bu", "su", "ile", "icin", "gibi", "daha", "ama", "veya", "ya", "var", "yok", "ne", "mi", "mu",
        "da", "ki", "cok", "olarak", "olan", "sonra", "once", "kadar", "tum", "tek", "iki", "uc", "yeniden",
        "simdi", "burada", "orada", "bunu", "bunlar", "sen", "siz", "biz", "ben", "onu", "ona", "beni", "seni",
        "nasil", "neden", "nerede", "hangi", "hem", "hep", "hic", "bile", "artik", "yine", "zaten", "sadece",
        "lutfen", "tamam", "evet", "hayir", "olsun", "degil", "edin", "etmek", "olmak", "yap", "yapin",
        // arayüz sözcükleri
        "iptal", "kapat", "devam", "geri", "ileri", "ayarlar", "ayar", "oyna", "kaydet", "yukle", "yeni", "oyun",
        "envanter", "harita", "grafik", "kontroller", "hesap", "profil", "ekle", "filtre", "hepsi", "tumu",
        "seviye", "karakter", "silah", "zirh", "esya", "altin", "oyuncu", "oyuncular", "sunucu", "baglanti",
        "kapali", "acik", "dakika", "saniye", "saat", "hafta", "sayfa", "liste", "bilgi", "uyari", "hata",
        "basarili", "tamamlandi", "indir", "guncelle", "surum", "izle", "paylas", "gonder", "kullan", "satin",
        "magaza", "giris", "cikis", "oturum", "sifre", "kullanici", "adres", "arama", "sonuc", "sonuclar", "ana",
        "sayfasi", "yardim", "hakkinda", "dil", "goster", "gizle", "baslat", "durdur", "ekran", "pencere", "ses",
        "muzik", "efekt", "zorluk", "kolay", "orta", "zor", "gorev", "gorevler", "yetenek", "yetenekler", "beceri",
        "sandik", "dukkan", "satici", "tuccar", "saglik", "hasar", "saldiri", "savunma", "hiz", "guc",
    };

    private static readonly HashSet<string> English = new(StringComparer.Ordinal)
    {
        "the", "a", "an", "and", "or", "of", "to", "in", "on", "at", "for", "with", "from", "by", "is", "are", "was",
        "were", "be", "been", "it", "its", "this", "that", "these", "those", "you", "your", "we", "our", "they",
        "their", "he", "she", "his", "her", "i", "me", "my", "not", "no", "yes", "all", "any", "can", "will",
        "would", "should", "could", "have", "has", "had", "do", "does", "did", "what", "which", "who", "where",
        "when", "how", "why", "there", "here", "more", "most", "some", "new", "open", "close", "start", "continue",
        "options", "settings", "play", "quit", "exit", "back", "save", "load", "game", "level", "map", "inventory",
        "quest", "quests", "skill", "skills", "item", "items", "equip", "attack", "damage", "health", "life",
        "mana", "gold", "select", "confirm", "cancel", "accept", "apply", "reset", "default", "menu", "help",
        "press", "hold", "use", "show", "hide", "enter", "return", "resume", "character", "stash", "chest", "buy",
        "sell", "trade", "upgrade", "unlock", "locked", "find", "get", "go", "up", "down", "left", "right", "off",
        "out", "over", "into", "about", "after", "before", "only", "just", "also", "than", "then", "now", "if",
        "but", "so", "as", "one", "two", "three", "time", "world", "area", "player", "enemy", "enemies", "weapon",
        "armor", "armour", "gear", "loading", "online", "offline", "friends", "party", "join", "leave", "invite",
        "store", "shop", "search", "filter", "sort", "view", "edit", "delete", "remove", "add", "next", "previous",
        "ok", "okay", "done", "ready", "waiting", "connecting", "connected", "disconnected", "error", "warning",
        "remote", "controller", "keyboard", "mouse", "audio", "video", "graphics", "display", "sound", "music",
        "difficulty", "easy", "normal", "hard", "chapter", "mission", "objective", "reward", "rewards", "you're",
        "don't", "can't", "it's", "i'm", "let's", "won't", "isn't", "that's", "must", "may", "might", "need",
        "want", "know", "see", "come", "take", "make", "give", "tell", "say", "said", "way", "well", "very",
        "much", "many", "each", "every", "other", "such", "same", "own", "still", "again", "never", "always",
    };

    // Türkçede olmayan harf çiftleri (ç ve ş yerine ch/sh yazılmaz, th/ph/wh/ck/gh hiç yoktur).
    private static readonly string[] EnglishPairs = ["th", "sh", "ch", "ck", "gh", "ph", "wh", "ee", "oo", "ea", "ou", "ow", "aw"];

    // Türkçe ekler (İngilizcede bu sonlarla biten sık sözcük yok).
    private static readonly string[] TurkishEndings =
        ["yor", "iyor", "uyor", "yorsun", "yorum", "mak", "mek", "lari", "leri", "larin", "lerin", "ndan", "nden",
         "inda", "inde", "unda", "sini", "sina", "iyla", "iyle", "uyla", "uyle", "abilir", "ebilir", "miyor", "mayin", "meyin", "iniz", "niz"];

    /// <summary>Yazı Türkçe görünüyor mu (çevrilmemeli mi)?</summary>
    public static bool LooksTurkish(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        double tr = 0, en = 0;
        int words = 0;
        foreach (var raw in Words(text))
        {
            words++;
            var w = raw.ToLowerInvariant();
            var ascii = Fold(w);
            if (raw.AsSpan().IndexOfAny(TurkishLetters) >= 0) tr += 2;
            if (Turkish.Contains(ascii)) tr += 1.5;
            if (English.Contains(w)) en += 1.5;
            if (w.AsSpan().IndexOfAny("qwx") >= 0) en += 1;
            else if (w.Length >= 3 && EnglishPairs.Any(p => w.Contains(p, StringComparison.Ordinal))) en += 0.75;
            if (w.Length >= 5 && TurkishEndings.Any(e => ascii.EndsWith(e, StringComparison.Ordinal))) tr += 1;
        }
        if (words == 0) return false;
        return tr >= 1.5 && tr > en;
    }

    private static IEnumerable<string> Words(string text)
    {
        int start = -1;
        for (int i = 0; i <= text.Length; i++)
        {
            bool letter = i < text.Length && (char.IsLetter(text[i]) || text[i] == '\'' && start >= 0);
            if (letter) { if (start < 0) start = i; }
            else if (start >= 0)
            {
                yield return text[start..i].TrimEnd('\'');
                start = -1;
            }
        }
    }

    /// <summary>Türkçe harfleri ASCII karşılığına indirir ("çıkış" → "cikis"), sözlük aramasında harfsiz yazımı da yakalamak için.</summary>
    private static string Fold(string w)
    {
        if (w.AsSpan().IndexOfAny(TurkishLetters) < 0) return w;
        return string.Create(w.Length, w, (span, src) =>
        {
            for (int i = 0; i < src.Length; i++)
                span[i] = src[i] switch
                {
                    'ç' => 'c', 'ğ' => 'g', 'ı' => 'i', 'ö' => 'o', 'ş' => 's', 'ü' => 'u',
                    _ => src[i],
                };
        });
    }
}
