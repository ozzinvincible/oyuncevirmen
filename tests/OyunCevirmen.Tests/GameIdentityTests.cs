using System.Text;
using OyunCevirmen.Core.RemotePlay;
using OyunCevirmen.Core.Settings;
using Xunit;

namespace OyunCevirmen.Tests;

public class GameIdentityTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "oc-kimlik-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }

    private string Touch(string relative, string content = "")
    {
        var p = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, content, Encoding.UTF8);
        return p;
    }

    [Theory]
    [InlineData("Assassin's Creed® Black Flag Resynced", "assassins-creed-black-flag-resynced")]
    [InlineData("ELDEN RING™", "elden-ring")]
    [InlineData("Marvel’s Spider-Man 2", "marvels-spider-man-2")]
    [InlineData("Shadow of the Tomb Raider: Definitive Edition", "shadow-of-the-tomb-raider")]
    [InlineData("Pokémon Çılgın Şölen", "pokemon-cilgin-solen")]
    public void Slug_makes_server_ids(string title, string expected) => Assert.Equal(expected, GameIdentity.Slug(title));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("™ ® ©")]
    [InlineData("!!!")]
    public void Slug_rejects_empty_names(string? title) => Assert.Null(GameIdentity.Slug(title));

    [Fact]
    public void Steam_manifest_gives_name_and_appid()
    {
        Touch(@"SteamLibrary\steamapps\appmanifest_10.acf", "\"AppState\"\n{\n\t\"appid\"\t\t\"10\"\n\t\"name\"\t\t\"Other\"\n\t\"installdir\"\t\t\"Other\"\n}");
        Touch(@"SteamLibrary\steamapps\appmanifest_2778580.acf",
            "\"AppState\"\n{\n\t\"appid\"\t\t\"2778580\"\n\t\"name\"\t\t\"Assassin's Creed Black Flag Resynced\"\n\t\"installdir\"\t\t\"Assassin's Creed Black Flag Resynced\"\n}");
        var exe = Touch(@"SteamLibrary\steamapps\common\Assassin's Creed Black Flag Resynced\bin\ACBF.exe");
        var g = StoreManifests.Identify(exe, Path.Combine(_root, "yok"));
        Assert.NotNull(g);
        Assert.Equal("assassins-creed-black-flag-resynced", g!.Id);
        Assert.Equal("steam", g.Source);
        Assert.Equal("2778580", g.StoreId);
    }

    [Fact]
    public void Epic_manifest_matches_install_location()
    {
        var game = Path.Combine(_root, "epicgames", "ShadowoftheTombRaider");
        Touch(@"manifests\a.item", "{\"DisplayName\":\"Shadow of the Tomb Raider: Definitive Edition\",\"AppName\":\"890d9cf396d04922a1559333df419fed\",\"InstallLocation\":"
                                   + System.Text.Json.JsonSerializer.Serialize(game) + "}");
        Touch(@"manifests\bozuk.item", "{bozuk");
        var exe = Touch(@"epicgames\ShadowoftheTombRaider\SOTTR.exe");
        var g = StoreManifests.Identify(exe, Path.Combine(_root, "manifests"));
        Assert.Equal("shadow-of-the-tomb-raider", g?.Id);
        Assert.Equal("Shadow of the Tomb Raider", g?.Title);
        Assert.Equal("epic", g?.Source);
    }

    [Fact]
    public void Epic_does_not_match_a_sibling_folder_with_same_prefix()
    {
        var game = Path.Combine(_root, "epic", "Game");
        Touch(@"manifests\a.item", "{\"DisplayName\":\"Game One\",\"AppName\":\"x\",\"InstallLocation\":" + System.Text.Json.JsonSerializer.Serialize(game) + "}");
        var exe = Touch(@"epic\Game2\g.exe");
        Assert.Null(StoreManifests.Identify(exe, Path.Combine(_root, "manifests")));
    }

    [Fact]
    public void Xbox_config_is_read_and_ms_resource_is_rejected()
    {
        Touch(@"xbox\Forza\MicrosoftGame.config",
            "<?xml version=\"1.0\"?><Game configVersion=\"1\"><Identity Name=\"Microsoft.Forza\" Publisher=\"CN=x\" Version=\"1.0.0.0\"/>"
            + "<ShellVisuals DefaultDisplayName=\"Forza Horizon 5\" PublisherDisplayName=\"Microsoft\"/></Game>");
        var exe = Touch(@"xbox\Forza\Content\forza.exe");
        Assert.Equal("forza-horizon-5", StoreManifests.Identify(exe, Path.Combine(_root, "yok"))?.Id);

        Touch(@"xbox\Other\MicrosoftGame.config", "<Game><Identity Name=\"x\"/><ShellVisuals DefaultDisplayName=\"ms-resource:Title\"/></Game>");
        Assert.Null(StoreManifests.Identify(Touch(@"xbox\Other\o.exe"), Path.Combine(_root, "yok")));
    }

    [Fact]
    public void Gog_info_is_read()
    {
        Touch(@"gog\Witcher\goggame-1207664663.info", "{\"gameId\":\"1207664663\",\"name\":\"The Witcher 3: Wild Hunt - Game of the Year Edition\"}");
        var exe = Touch(@"gog\Witcher\bin\x64\witcher3.exe");
        var g = StoreManifests.Identify(exe, Path.Combine(_root, "yok"));
        Assert.Equal("the-witcher-3-wild-hunt", g?.Id);
        Assert.Equal("gog", g?.Source);
    }

    [Fact]
    public void Unknown_exe_has_no_identity()
    {
        var exe = Touch(@"oyunlar\Korsan\game.exe");
        Assert.Null(StoreManifests.Identify(exe, Path.Combine(_root, "yok")));
        Assert.Null(StoreManifests.Identify(null));
    }

    [Fact]
    public void Ps5_reply_carries_running_title()
    {
        var reply = "HTTP/1.1 200 Ok\nhost-id:ABC\nhost-type:PS5\nhost-name:PS5-123\nrunning-app-titleid:PPSA01234\nrunning-app-name:Ghost of Yōtei\n";
        var c = Ps5Discovery.Parse(Encoding.UTF8.GetBytes(reply), "192.168.1.5");
        Assert.Equal("PPSA01234", c?.RunningAppId);
        var g = GameIdentity.FromPs5(c?.RunningAppId, c?.RunningApp);
        Assert.Equal("ghost-of-yotei", g?.Id);
        Assert.Equal("ps5", g?.Source);
    }

    [Theory]
    [InlineData("NPXS40002", "Home")]
    [InlineData(null, null)]
    [InlineData("PPSA01234", "")]
    public void Ps5_system_apps_are_not_games(string? id, string? name) => Assert.Null(GameIdentity.FromPs5(id, name));

    [Fact]
    public void Pool_id_prefers_registry_pack_then_identity()
    {
        var bf = GameIdentity.Create("Assassin's Creed Black Flag Resynced", "steam", "1");
        // Depodaki ana yama yüklü ve aynı oyun: onun kimliği.
        Assert.Equal("shadow-of-the-tomb-raider",
            GameIdentity.PoolGameId("shadow-of-the-tomb-raider", "Shadow of the Tomb Raider", true, GameIdentity.Create("Shadow of the Tomb Raider", "epic", "x")));
        // Havuz dosyası yüklü: "pool-" atılır.
        Assert.Equal("assassins-creed-black-flag-resynced",
            GameIdentity.PoolGameId("pool-assassins-creed-black-flag-resynced", "Assassins Creed Black Flag Resynced (ek satırlar)", true, bf));
        // Yama yok: tanınan oyun.
        Assert.Equal("assassins-creed-black-flag-resynced", GameIdentity.PoolGameId(null, null, false, bf));
        // Başka oyunun yaması kalmış (PS5'te oyun değişti): tanınan oyun.
        Assert.Equal("assassins-creed-black-flag-resynced", GameIdentity.PoolGameId("gta-6", "Grand Theft Auto VI", true, bf));
        // Kullanıcının kendi yaması, tanınmayan oyun: gönderilmez.
        Assert.Null(GameIdentity.PoolGameId("benim-yamam", "Benim", false, null));
        // Tanıma yok ama depo yaması yüklü: bugünkü davranış.
        Assert.Equal("gta-6", GameIdentity.PoolGameId("gta-6", "Grand Theft Auto VI", true, null));
    }
}
