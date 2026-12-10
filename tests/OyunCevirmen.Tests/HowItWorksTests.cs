using OyunCevirmen.Core.Help;
using Xunit;

namespace OyunCevirmen.Tests;

public class HowItWorksTests
{
    [Fact]
    public void Has_four_guides()
    {
        Assert.Equal(new[] { HelpPath.Ps5, HelpPath.Pc, HelpPath.FullScreen, HelpPath.Dubbing },
            HowItWorksContent.All.Select(g => g.Path).ToArray());
        Assert.All(HowItWorksContent.All, g => Assert.InRange(g.Steps.Count, 3, 5));
        Assert.All(HowItWorksContent.All, g => Assert.False(string.IsNullOrWhiteSpace(g.ActionText)));
    }

    [Fact]
    public void Dubbing_guide_names_stream_window_and_site()
    {
        var g = HowItWorksContent.For(HelpPath.Dubbing);
        Assert.Contains(g.Steps, s => s.Text.Contains("Oyun Çevirmen · PS5 görüntüsü"));
        Assert.Contains("capiche.gg", g.Intro + string.Join(" ", g.Steps.Select(s => s.Text)));
    }

    [Fact]
    public void Dubbing_site_opens_only_after_confirmation()
    {
        var g = HowItWorksContent.For(HelpPath.Dubbing);
        Assert.Contains("capiche.gg", g.Steps[0].Title);
        Assert.DoesNotContain(g.Steps, s => s.Text.Contains("kendiliğinden açılır"));
        Assert.StartsWith("Onayla", g.ActionText);
    }

    [Fact]
    public void Ps5_guide_mentions_pairing_screen()
    {
        var g = HowItWorksContent.For(HelpPath.Ps5);
        Assert.Contains(g.Steps, s => s.Text.Contains("Aygıtı Eşle"));
    }

    [Fact]
    public void Ps5_guide_starts_with_second_account_and_sony_only_password()
    {
        var g = HowItWorksContent.For(HelpPath.Ps5);
        Assert.Contains("ikinci", g.Steps[0].Title);
        Assert.Contains(g.Steps, s => s.Text.Contains("sony.com") && s.Text.Contains("görmez"));
    }
}
