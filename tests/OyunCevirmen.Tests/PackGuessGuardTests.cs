using OyunCevirmen.Core.Translation;
using Xunit;

namespace OyunCevirmen.Tests;

/// <summary>Oyun tanındıysa altyazı tahmini başka oyunun yamasına geçirmez: ayrım PackCatalog.SameGame ile yapılır.</summary>
public class PackGuessGuardTests
{
    [Fact]
    public void Gta6_is_not_the_same_game_as_modern_warfare_2019()
    {
        Assert.False(PackCatalog.SameGame("Call of Duty: Modern Warfare (2019)", null, "Grand Theft Auto VI"));
        Assert.True(PackCatalog.SameGame("Grand Theft Auto VI", null, "Grand Theft Auto VI"));
    }
}
