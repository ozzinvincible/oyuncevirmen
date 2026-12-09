using OyunCevirmen.Core.Translation;
using Xunit;

namespace OyunCevirmen.Tests;

public class PackSyncTests
{
    private const string Catalog = """
        {"bicim":1,"guncelleme":"2026-12-09T14:00:00Z","yamalar":[
          {"id":"gta-6","baslik":"Grand Theft Auto VI","boyut":25271152,"sha256":"AAA111","havuz":false},
          {"id":"pool-gta-5","baslik":"Grand Theft Auto V (ek satırlar)","boyut":78054,"sha256":"bbb222","havuz":true},
          {"id":"../x","baslik":"kötü","boyut":1,"sha256":"c","havuz":false},
          {"id":"A B","baslik":"kötü","boyut":1,"sha256":"d","havuz":false}
        ]}
        """;

    [Fact]
    public void ParsesCatalog()
    {
        var list = PackSync.ParseCatalog(Catalog);
        Assert.Equal(2, list.Count);
        Assert.Equal("gta-6", list[0].Id);
        Assert.Equal("Grand Theft Auto VI", list[0].Title);
        Assert.Equal(25271152, list[0].Size);
        Assert.Equal("aaa111", list[0].Sha256);
        Assert.Equal("gta-6.json.gz", list[0].FileName);
        Assert.True(list[1].Pool);
    }

    [Fact]
    public void RejectsUnsafeIds()
    {
        var ids = PackSync.ParseCatalog(Catalog).Select(p => p.Id).ToList();
        Assert.DoesNotContain("../x", ids);
        Assert.DoesNotContain("A B", ids);
    }

    [Fact]
    public void UnknownFormatIsEmpty()
    {
        Assert.Empty(PackSync.ParseCatalog("""{"bicim":9,"yamalar":[{"id":"a","baslik":"a","boyut":1,"sha256":"a"}]}"""));
        Assert.Empty(PackSync.ParseCatalog("bozuk"));
    }

    [Fact]
    public void PlansNewAndChanged()
    {
        var remote = PackSync.ParseCatalog(Catalog);
        var local = new Dictionary<string, string> { ["gta-6"] = "old" };
        var plan = PackSync.Plan(remote, local, new HashSet<string> { "gta-6" });
        Assert.Equal(new[] { "gta-6", "pool-gta-5" }, plan.Download.Select(p => p.Id).OrderBy(x => x));
        Assert.Empty(plan.Delete);
    }

    [Fact]
    public void UpToDateNeedsNothing()
    {
        var remote = PackSync.ParseCatalog(Catalog);
        var local = new Dictionary<string, string> { ["gta-6"] = "aaa111", ["pool-gta-5"] = "BBB222" };
        var plan = PackSync.Plan(remote, local, new HashSet<string> { "gta-6", "pool-gta-5" });
        Assert.Empty(plan.Download);
        Assert.Empty(plan.Delete);
    }

    [Fact]
    public void DeletesOnlyOwnedMissing()
    {
        var remote = PackSync.ParseCatalog(Catalog);
        var local = new Dictionary<string, string> { ["gta-6"] = "aaa111", ["pool-gta-5"] = "bbb222", ["eski-oyun"] = "x", ["benim-yamam"] = "y" };
        var plan = PackSync.Plan(remote, local, new HashSet<string> { "gta-6", "pool-gta-5", "eski-oyun" });
        Assert.Equal(new[] { "eski-oyun" }, plan.Delete);
    }

    [Fact]
    public void KeepsUserOwnPackEvenIfCatalogHasSameId()
    {
        // Kullanıcının kendi koyduğu (bizim indirmediğimiz) aynı adlı dosya: üzerine yazılmaz.
        var remote = PackSync.ParseCatalog(Catalog);
        var local = new Dictionary<string, string> { ["gta-6"] = "kendi" };
        var plan = PackSync.Plan(remote, local, new HashSet<string>());
        Assert.DoesNotContain(plan.Download, p => p.Id == "gta-6");
        Assert.Contains(plan.Download, p => p.Id == "pool-gta-5");
    }

    [Fact]
    public void Sha256OfStream()
    {
        using var ms = new MemoryStream("abc"u8.ToArray());
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", PackSync.Sha256Of(ms));
    }

    [Fact]
    public void ResolvesMovedPackPath()
    {
        var packs = new[]
        {
            new PackEntry("gta-6", "Grand Theft Auto VI", @"C:\Veri\yamalar\gta-6.json.gz", 10, "Oyun Çevirmen"),
        };
        Assert.Equal(@"C:\Veri\yamalar\gta-6.json.gz",
            PackCatalog.ResolvePath(@"C:\Yok\GameTranslator\packs\gta-6.json.gz", packs));
        Assert.Null(PackCatalog.ResolvePath(@"C:\Yok\baska.json.gz", packs));
        Assert.Null(PackCatalog.ResolvePath("", packs));
    }
}
