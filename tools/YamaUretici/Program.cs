using System.Text;

namespace YamaUretici;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            Console.Error.WriteLine("Durduruluyor… (biten parçalar kaydedildi; yeniden çalıştırınca kaldığı yerden sürer)");
            cts.Cancel();
        };
        return await Uygulama.CalistirAsync(args, Console.Out, cts.Token);
    }
}

/// <summary>Komut satırı: komutu ve seçenekleri ayrıştırıp aşamayı çalıştırır.</summary>
internal static class Uygulama
{
    public const string Yardim = """
        Yama Üretici — Oyun Çevirmen hazır yamalarını tek yöntemle üretir.

        Kullanım: YamaUretici <komut> --calisma <klasör> [seçenekler]

          topla   <döküm.csv|jsonl>...   Dökümü (id, scene, speaker, en) okur, anahtara göre tekilleştirir.
          cevir   --oyun <kimlik>        40'lık parçalarla, bağlam + sözlükle çevirir (kaldığı yerden sürer).
          denetle --oyun <kimlik>        Kural denetimi + yapay zekâ editör geçişi; denetim-raporu.md yazar.
          paketle --oyun <kimlik>        <kimlik>.json.gz yama dosyasını (uygulamanın biçimi) yazar.
          ornek                          Rastgele 200 satırı "EN | TR" yazdırır (insan kontrolü için).

        Seçenekler:
          --calisma <klasör>     Çalışma klasörü (varsayılan: calisma/<oyun>)
          --oyun <kimlik>        Oyun kimliği (yama dosya adı; ör. red-dead-redemption-2)
          --sozluk <dosya>       Sözlük (varsayılan: sozluk/<oyun>.json)
          --motor <ad>           gemini | claude | sahte (varsayılan: gemini)
          --sahte                --motor sahte ile aynı (ücretli API çağırmaz)
          --model <ad>           Model (gemini: gemini-flash-latest, claude: claude-haiku-5-5)
          --efor <low|medium|high>  Claude efor düzeyi (cevir: low, denetle: medium)
          --parca <n>            Parça boyu (varsayılan 40)
          --en-fazla <n>         Bu çalıştırmada en çok n satır işle (deneme için)
          --yalniz-kural         denetle: yapay zekâ çağırmadan yalnız kural denetimi
          --yeniden              denetle: daha önce denetlenmiş satırları da yeniden denetle
          --baslik <ad>          Yama başlığı (varsayılan: sözlükteki title)
          --kaynak <metin>       Yamadaki "source" alanı
          --cikti <klasör>       paketle: çıktı klasörü (varsayılan: <calisma>/paket)
          --isaretlileri-alma    paketle: işaretli satırları yamaya koyma
          --adet <n> --tohum <n> ornek: satır sayısı ve rastgelelik tohumu

        Anahtarlar yalnız ortam değişkeninden okunur: GEMINI_API_KEY, ANTHROPIC_API_KEY.
        """;

    private static readonly HashSet<string> Bayraklar = ["sahte", "yalniz-kural", "yeniden", "isaretlileri-alma", "yardim", "help"];

    public static async Task<int> CalistirAsync(string[] args, TextWriter cikti, CancellationToken ct)
    {
        try
        {
            var (komut, secenek, konum) = Ayristir(args);
            if (komut is null or "yardim" or "help" || secenek.ContainsKey("yardim") || secenek.ContainsKey("help"))
            {
                cikti.WriteLine(Yardim);
                return komut is null ? 1 : 0;
            }

            string? oyun = secenek.GetValueOrDefault("oyun");
            var calismaYolu = secenek.GetValueOrDefault("calisma")
                ?? (oyun is not null ? Path.Combine("calisma", oyun) : throw new KullaniciHatasi("--calisma ya da --oyun gerekli."));
            var c = new Calisma(calismaYolu);
            int parca = Sayi(secenek, "parca") ?? 40;
            if (parca < 1) throw new KullaniciHatasi("--parca en az 1 olmalı.");

            switch (komut)
            {
                case "topla":
                {
                    if (konum.Count == 0) throw new KullaniciHatasi("topla: en az bir döküm dosyası verin.");
                    var s = Toplayici.Topla(konum);
                    c.SatirlariYaz(s.Satirlar);
                    cikti.WriteLine($"{s.Okunan} satır okundu: {s.Satirlar.Count} tekil, {s.Yinelenen} yinelenen, {s.Bos} boş atlandı → {c.SatirYolu}");
                    return 0;
                }
                case "cevir":
                {
                    var (sozluk, baslik) = SozlukVeBaslik(secenek, GerekliOyun(oyun), cikti);
                    var motor = MotorAl(secenek);
                    return await Asamalar.CevirAsync(c, motor, sozluk, baslik, parca, Sayi(secenek, "en-fazla"),
                        secenek.GetValueOrDefault("efor") ?? "low", cikti, ct);
                }
                case "denetle":
                {
                    var (sozluk, baslik) = SozlukVeBaslik(secenek, GerekliOyun(oyun), cikti);
                    var motor = secenek.ContainsKey("yalniz-kural") ? null : MotorAl(secenek);
                    return await Asamalar.DenetleAsync(c, motor, sozluk, baslik, parca, Sayi(secenek, "en-fazla"),
                        secenek.GetValueOrDefault("efor") ?? "medium", secenek.ContainsKey("yeniden"), cikti, ct);
                }
                case "paketle":
                {
                    var id = GerekliOyun(oyun);
                    if (!System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-z0-9][a-z0-9-]*$"))
                        throw new KullaniciHatasi("Oyun kimliği yalnız küçük harf, rakam ve tire içermeli (ör. red-dead-redemption-2).");
                    var (_, baslik) = SozlukVeBaslik(secenek, id, cikti);
                    var kaynak = secenek.GetValueOrDefault("kaynak") ?? $"YamaUretici, {DateTime.Now:yyyy-MM-dd}";
                    var sonuc = Asamalar.Paketle(c, id, baslik, kaynak, secenek.GetValueOrDefault("cikti") ?? Path.Combine(c.Klasor, "paket"),
                        secenek.ContainsKey("isaretlileri-alma"));
                    cikti.WriteLine($"Yama yazıldı: {sonuc.Yol}");
                    cikti.WriteLine($"  {sonuc.Satir} satır, {sonuc.Parca} cümle parçası; {sonuc.Eksik} çevrilmemiş, {sonuc.Atlanan} işaretli atlandı.");
                    return 0;
                }
                case "ornek":
                    Asamalar.Ornek(c, Sayi(secenek, "adet") ?? 200, Sayi(secenek, "tohum"), cikti);
                    return 0;
                default:
                    throw new KullaniciHatasi($"Bilinmeyen komut: {komut}. Yardım için: YamaUretici yardim");
            }
        }
        catch (KullaniciHatasi e)
        {
            cikti.WriteLine("Hata: " + e.Message);
            return 1;
        }
        catch (OperationCanceledException)
        {
            cikti.WriteLine("Durduruldu.");
            return 130;
        }
    }

    internal static (string? Komut, Dictionary<string, string> Secenek, List<string> Konum) Ayristir(string[] args)
    {
        string? komut = null;
        var secenek = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var konum = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (a.StartsWith("--"))
            {
                var ad = a[2..];
                string? deger = null;
                int esit = ad.IndexOf('=');
                if (esit > 0) { deger = ad[(esit + 1)..]; ad = ad[..esit]; }
                if (deger is null && !Bayraklar.Contains(ad))
                {
                    if (i + 1 >= args.Length) throw new KullaniciHatasi($"--{ad} için değer verilmedi.");
                    deger = args[++i];
                }
                secenek[ad] = deger ?? "1";
            }
            else if (komut is null) komut = a.ToLowerInvariant();
            else konum.Add(a);
        }
        return (komut, secenek, konum);
    }

    private static string GerekliOyun(string? oyun) => oyun ?? throw new KullaniciHatasi("--oyun <kimlik> gerekli.");

    private static int? Sayi(Dictionary<string, string> s, string ad) =>
        s.TryGetValue(ad, out var v) ? int.TryParse(v, out var n) ? n : throw new KullaniciHatasi($"--{ad} bir sayı olmalı.") : null;

    private static IMotor MotorAl(Dictionary<string, string> s) =>
        Motorlar.Olustur(s.ContainsKey("sahte") ? "sahte" : s.GetValueOrDefault("motor") ?? "gemini", s.GetValueOrDefault("model"));

    /// <summary>Sözlük: --sozluk; yoksa ./sozluk/&lt;oyun&gt;.json; yoksa aracın yanındaki sozluk/; o da yoksa boş (uyarıyla).</summary>
    private static (Sozluk Sozluk, string Baslik) SozlukVeBaslik(Dictionary<string, string> s, string oyun, TextWriter cikti)
    {
        Sozluk sozluk;
        if (s.TryGetValue("sozluk", out var yol))
        {
            if (!File.Exists(yol)) throw new KullaniciHatasi($"Sözlük bulunamadı: {yol}");
            sozluk = Sozluk.Yukle(yol);
        }
        else
        {
            var adaylar = new[] { Path.Combine("sozluk", oyun + ".json"), Path.Combine(AppContext.BaseDirectory, "sozluk", oyun + ".json") };
            var bulunan = adaylar.FirstOrDefault(File.Exists);
            if (bulunan is null) cikti.WriteLine($"Uyarı: sozluk/{oyun}.json yok; yalnız genel kurallarla devam ediliyor.");
            sozluk = bulunan is null ? Sozluk.Bos : Sozluk.Yukle(bulunan);
        }
        var baslik = s.GetValueOrDefault("baslik") ?? sozluk.Title ?? oyun;
        return (sozluk, baslik);
    }
}
