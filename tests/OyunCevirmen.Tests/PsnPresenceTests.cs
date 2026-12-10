using System.Text.Json;
using OyunCevirmen.Core.RemotePlay;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.Tests;

public class PsnPresenceTests
{
    private const string Sample = """
    {"basicPresences":[
      {"accountId":"111","availability":"availableToPlay","primaryPlatformInfo":{"onlineStatus":"online","platform":"PS5"},
       "gameTitleInfoList":[{"npTitleId":"PPSA01234_00","titleName":"Grand Theft Auto VI","format":"PS5","launchPlatform":"PS5"}]},
      {"accountId":"222","availability":"availableToPlay","primaryPlatformInfo":{"onlineStatus":"online","platform":"PS5"}},
      {"accountId":"333","primaryPlatformInfo":{"onlineStatus":"online","platform":"PS4"},
       "gameTitleInfoList":[{"npTitleId":"CUSA00419_00","titleName":"Bloodborne","format":"PS4","launchPlatform":"PS4"}]}
    ]}
    """;

    [Fact]
    public void Parse_keeps_only_ps5_games()
    {
        using var doc = JsonDocument.Parse(Sample);
        var list = PsnPresence.Parse(doc.RootElement);
        var p = Assert.Single(list);
        Assert.Equal("111", p.AccountId);
        Assert.Equal("Grand Theft Auto VI", p.TitleName);
        Assert.Equal("PPSA01234_00", p.TitleId);
    }

    [Fact]
    public void Parse_reads_single_presence_answer()
    {
        using var doc = JsonDocument.Parse("""{"basicPresence":{"accountId":"9","gameTitleInfoList":[{"npTitleId":"PPSA1_00","titleName":"Mafia: The Old Country","launchPlatform":"PS5"}]}}""");
        Assert.Equal("Mafia: The Old Country", Assert.Single(PsnPresence.Parse(doc.RootElement)).TitleName);
    }

    [Fact]
    public void Choose_prefers_self_then_known_player_then_single_friend()
    {
        var self = new PsnPlaying("1", "PPSA1_00", "Game A", "PS5");
        var friendB = new PsnPlaying("2", "PPSA2_00", "Game B", "PS5");
        var friendC = new PsnPlaying("3", "PPSA3_00", "Game C", "PS5");
        Assert.Equal(self, PsnPresence.Choose([friendB, self], "1", "2"));
        Assert.Equal(friendC, PsnPresence.Choose([friendB, friendC], "1", "3"));
        Assert.Equal(friendB, PsnPresence.Choose([friendB], "1", null));
        Assert.Null(PsnPresence.Choose([friendB, friendC], "1", null)); // iki arkadaş, iki oyun: bilinemez
        Assert.Null(PsnPresence.Choose([], "1", null));
    }

    [Fact]
    public void Identity_from_psn_uses_title_and_title_id()
    {
        var id = PsnPresence.Identity(new PsnPlaying("1", "ppsa01234_00", "Grand Theft Auto VI™", "PS5"));
        Assert.NotNull(id);
        Assert.Equal("grand-theft-auto-vi", id!.Id);
        Assert.Equal("psn", id.Source);
        Assert.Equal("PPSA01234_00", id.StoreId);
    }
}

public class ManualGameTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Manual_game_on_pc_profile_never_expires()
    {
        var id = GameIdentity.Manual("Ghost of Yōtei", Now.AddDays(-30), console: false, Now);
        Assert.Equal("ghost-of-yotei", id!.Id);
        Assert.Equal("elle", id.Source);
    }

    [Fact]
    public void Manual_game_on_ps5_profile_expires_after_8_hours()
    {
        Assert.NotNull(GameIdentity.Manual("Ghost of Yōtei", Now.AddHours(-7), console: true, Now));
        Assert.Null(GameIdentity.Manual("Ghost of Yōtei", Now.AddHours(-9), console: true, Now));
        Assert.Null(GameIdentity.Manual("Ghost of Yōtei", null, console: true, Now));
        Assert.Null(GameIdentity.Manual("  ", Now, console: false, Now));
    }

    [Fact]
    public void Pool_id_uses_manual_game_when_no_pack()
    {
        var manual = GameIdentity.Manual("Ghost of Yōtei", Now, console: false, Now);
        Assert.Equal("ghost-of-yotei", GameIdentity.PoolGameId(null, null, false, manual));
    }
}
