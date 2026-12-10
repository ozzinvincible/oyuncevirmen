using System.IO.Compression;
using System.Text.Json.Nodes;
using OyunCevirmen.Core.Translation;
using YamaUretici;

namespace YamaUretici.Tests;

public class KuralDenetimiTests
{
    private static readonly Sozluk Sozluk = new()
    {
        Terms = new() { ["bounty"] = "ödül", ["Dead Eye"] = "Ölüm Gözü", ["Saint Denis Docks"] = "Saint Denis Rıhtımı", ["Docks"] = "Rıhtım" },
        Keep = ["Arthur", "Valentine"],
    };

    private static List<string> Turler(string en, string tr) => KuralDenetimi.Denetle(en, tr, Sozluk).Select(s => s.Tur).ToList();

    [Fact]
    public void Dogru_ceviride_sorun_yok() =>
        Assert.Empty(Turler("There's a bounty on Arthur in Valentine!", "Valentine'da Arthur'un başına ödül kondu!"));

    [Fact]
    public void Sozluk_terimi_ek_alabilir_ve_buyuk_kucuk_harf_onemsiz() =>
        Assert.Empty(Turler("Use Dead Eye.", "ölüm gözünü kullan."));

    [Fact]
    public void Sozluk_terimi_yoksa_sorun() =>
        Assert.Equal([KuralDenetimi.SozlukTuru], Turler("Collect the bounty.", "Parayı topla."));

    [Fact]
    public void Terim_kelime_icinde_gecerse_sayilmaz() =>
        Assert.Empty(Turler("The bountyhunter left.", "Avcı gitti."));

    [Fact]
    public void Uzun_terim_eslesince_icindeki_kisa_terim_ayrica_aranmaz() =>
        Assert.Empty(Turler("Meet me at Saint Denis Docks.", "Benimle Saint Denis Rıhtımı'nda buluş."));

    [Fact]
    public void Korunacak_ad_degisirse_sorun() =>
        Assert.Equal([KuralDenetimi.AdTuru], Turler("Arthur, wait.", "Artur, bekle."));

    [Fact]
    public void Korunacak_ad_ek_alabilir() =>
        Assert.Empty(Turler("Tell Arthur.", "Arthur'a söyle."));

    [Fact]
    public void Sayilar_korunmali()
    {
        Assert.Empty(Turler("I'll give you $1,000.", "Sana 1.000$ vereceğim."));
        Assert.Equal([KuralDenetimi.SayiTuru], Turler("Back by 9.", "Dokuzda dönerim."));
    }

    [Fact]
    public void Noktalama_korunmali()
    {
        Assert.Equal([KuralDenetimi.NoktalamaTuru], Turler("Are you mad?", "Delirdin mi."));
        Assert.Equal([KuralDenetimi.NoktalamaTuru], Turler("Run!", "Koş."));
        Assert.Equal([KuralDenetimi.NoktalamaTuru], Turler("Well...", "Şey."));
        Assert.Empty(Turler("Well...", "Şey…"));
    }

    [Fact]
    public void Yer_tutucu_korunmali() =>
        Assert.Equal([KuralDenetimi.YerTutucuTuru], Turler("We leave at dawn, {0}.", "Şafakta çıkıyoruz."));

    [Fact]
    public void Kufur_yumusarsa_ciddi_olmayan_uyari()
    {
        var s = KuralDenetimi.Denetle("Get the fuck out!", "Defol git!", Sozluk);
        Assert.Single(s);
        Assert.Equal(KuralDenetimi.KufurTuru, s[0].Tur);
        Assert.False(s[0].Ciddi);
        Assert.Empty(Turler("Get the fuck out!", "Siktir git!"));
    }

    [Fact]
    public void Denetim_duzeltmesi_kurali_bozarsa_isaretlenir()
    {
        var satir = new Satir("k", 0, "1", "", "", "Collect the bounty!");
        var iyi = Asamalar.Karar(satir, "Parayı topla!", KuralDenetimi.Denetle(satir.En, "Parayı topla!", Sozluk), ("duzelt", "Ödülü topla!", "sözlük"), Sozluk, "t");
        Assert.Equal("duzeltildi", iyi.Durum);
        Assert.Equal("Ödülü topla!", iyi.Tr);
        var kotu = Asamalar.Karar(satir, "Parayı topla!", [], ("duzelt", "Parayı al", null), Sozluk, "t");
        Assert.Equal("isaretli", kotu.Durum);
        var gozden = Asamalar.Karar(satir, "Parayı topla!", KuralDenetimi.Denetle(satir.En, "Parayı topla!", Sozluk), ("tamam", null, null), Sozluk, "t");
        Assert.Equal("isaretli", gozden.Durum);
    }
}

public class AnahtarTests
{
    [Theory]
    [InlineData("I'll be there in a minute, Arthur.")]
    [InlineData("  WE NEED MONEY, boys!!  ")]
    [InlineData("Café… “quoted” — {0}")]
    [InlineData("İstanbul'a 250 $")]
    public void Topla_anahtari_uygulamanin_anahtariyla_ayni(string en)
    {
        Assert.Equal(PackLibrary.HashKey(en), Toplayici.Anahtar(en));
        Assert.Matches("^[0-9a-f]{16}$", Toplayici.Anahtar(en));
    }

    [Fact]
    public void Bilinen_anahtar_degeri()
    {
        // CoreTests'teki GameTranslator biçimiyle aynı: sadeleştirme farkları aynı anahtarı verir.
        Assert.Equal(PackLibrary.HashKey("become lord"), Toplayici.Anahtar("Become Lord."));
    }

    [Fact]
    public void Csv_tirnakli_alanlari_okur()
    {
        var kayitlar = Toplayici.CsvKayitlari("id,en\n1,\"a, \"\"b\"\"\nc\"\n2,d\n").ToList();
        Assert.Equal(3, kayitlar.Count);
        Assert.Equal("a, \"b\"\nc", kayitlar[1][1]);
        Assert.Equal("d", kayitlar[2][1]);
    }
}

public class UctanUcaTests : IDisposable
{
    private readonly string _klasor = Path.Combine(Path.GetTempPath(), "yamauretici-test-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(_klasor, true); } catch { }
    }

    private async Task<(int Kod, string Cikti)> Calistir(params string[] args)
    {
        var w = new StringWriter();
        int kod = await Uygulama.CalistirAsync(args, w, CancellationToken.None);
        return (kod, w.ToString());
    }

    [Fact]
    public async Task Sahte_motorla_tam_akis_uygulamanin_yukleyebildigi_yama_uretir()
    {
        var veri = Path.Combine(AppContext.BaseDirectory, "veri");
        var dokum = Path.Combine(veri, "ornek-dokum.csv");
        var sozluk = Path.Combine(veri, "ornek.json");
        var calisma = Path.Combine(_klasor, "calisma");
        var ortak = new[] { "--calisma", calisma, "--oyun", "ornek", "--sozluk", sozluk };

        var (kod, cikti) = await Calistir(["topla", "--calisma", calisma, dokum]);
        Assert.Equal(0, kod);
        Assert.Contains("10 tekil, 1 yinelenen", cikti);

        (kod, _) = await Calistir(["cevir", .. ortak, "--sahte", "--parca", "4"]);
        Assert.Equal(0, kod);
        // Kaldığı yerden sürme: ikinci çalıştırmada çevrilecek satır kalmaz.
        (kod, cikti) = await Calistir(["cevir", .. ortak, "--sahte"]);
        Assert.Equal(0, kod);
        Assert.Contains("0 çevrilecek", cikti);

        (kod, _) = await Calistir(["denetle", .. ortak, "--sahte"]);
        Assert.Equal(0, kod);
        var rapor = File.ReadAllText(Path.Combine(calisma, "denetim-raporu.md"));
        Assert.Contains("| Denetlenmiş | 10 |", rapor);
        Assert.Contains("sözlük", rapor);
        Assert.True(File.Exists(Path.Combine(calisma, "ilerleme.json")));

        var paketKlasoru = Path.Combine(_klasor, "yamalar");
        (kod, cikti) = await Calistir(["paketle", .. ortak, "--cikti", paketKlasoru]);
        Assert.Equal(0, kod);
        var yol = Path.Combine(paketKlasoru, "ornek.json.gz");
        Assert.True(File.Exists(yol));

        // Biçim: gzip içinde format 2, anahtarlar 16 hane onaltılık.
        JsonObject kok;
        using (var gz = new GZipStream(File.OpenRead(yol), CompressionMode.Decompress))
            kok = JsonNode.Parse(gz)!.AsObject();
        Assert.Equal(2, kok["format"]!.GetValue<int>());
        Assert.Equal("ornek", kok["id"]!.GetValue<string>());
        Assert.Equal("Örnek Oyun", kok["title"]!.GetValue<string>());
        Assert.Equal(10, kok["entries"]!.AsObject().Count);
        Assert.All(kok["entries"]!.AsObject(), e => Assert.Matches("^[0-9a-f]{16}$", e.Key));

        // Uygulamanın kendi yükleyicisi (PackLibrary) ve katalog okuyucusu (PackCatalog) yamayı okur.
        var entry = PackCatalog.ReadHeader(yol, "test");
        Assert.NotNull(entry);
        Assert.Equal("ornek", entry!.Id);
        Assert.Equal("Örnek Oyun", entry.Title);

        var lib = new PackLibrary();
        lib.Load(yol);
        Assert.Equal("Örnek Oyun", lib.Title);
        foreach (var satir in File.ReadLines(dokum).Skip(1))
        {
            var en = Toplayici.CsvKayitlari(satir).First()[3];
            Assert.Equal("[TR] " + en, lib.Lookup(en));
        }
        // Konuşan önekli ve noktalaması farklı okuma da bulunur (uygulamanın sadeleştirmesiyle aynı anahtar).
        Assert.Equal("Arthur: [TR] Then stay out of Valentine, Arthur.", lib.Lookup("Arthur: then stay out of valentine arthur"));
        // Çok cümleli satırın tek cümlesi (segments; sahte çeviride ilk cümle "[TR] " önekini taşır).
        Assert.Equal("[TR] I'll ride to Saint Denis.", lib.Lookup("I'll ride to Saint Denis."));
        Assert.Equal("Maybe there's work there.", lib.Lookup("Maybe there's work there."));
        // Bozuk okunan uzun satır (fuzzy / PackNearIndex).
        Assert.Equal("[TR] Tell Van der Linde I'll be back at camp by 9.", lib.Lookup("Tell Van der Linbe I'll be back at carnp by 9."));

        // İnsan kontrolü örneği.
        (kod, cikti) = await Calistir(["ornek", "--calisma", calisma, "--adet", "5", "--tohum", "3"]);
        Assert.Equal(0, kod);
        Assert.Equal(5, cikti.Split('\n').Count(l => l.Contains(" | [TR] ")));
    }

    [Fact]
    public void Sahte_ceviri_yanitindaki_eksik_ve_gecersiz_kayitlar_atlanir()
    {
        var parca = new[] { new Satir("a", 0, "", "", "", "One."), new Satir("b", 1, "", "", "", "Two.") };
        var kayitlar = Asamalar.CevirileriCoz("```json\n{\"ceviriler\":[{\"i\":1,\"tr\":\"İki.\"},{\"i\":7,\"tr\":\"x\"},{\"i\":0,\"tr\":\"  \"}]}\n```", parca, "t");
        Assert.Single(kayitlar);
        Assert.Equal("b", kayitlar[0].K);
        Assert.Throws<MotorHatasi>(() => Asamalar.CevirileriCoz("yanıt yok", parca, "t"));
    }
}
