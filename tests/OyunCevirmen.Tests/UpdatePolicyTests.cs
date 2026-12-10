using OyunCevirmen.Core.Update;
using Xunit;

namespace OyunCevirmen.Tests;

public class UpdatePolicyTests
{
    [Theory]
    [InlineData("v1.0.25", "1.0.25", 0)]
    [InlineData("v1.0.25", "1.0.24", 1)]
    [InlineData("v1.0.25", "1.0.23", 2)]
    [InlineData("v1.0.25", "1.0.22", 3)]
    [InlineData("v1.0.25", "1.0.12", 13)]
    [InlineData("v1.0.24", "1.0.25", 0)]
    [InlineData("v1.1.0", "1.0.40", 2)]
    [InlineData("v1.1.3", "1.0.40", 5)]
    [InlineData("v2.0.0", "1.0.25", 2)]
    [InlineData("", "1.0.25", 0)]
    [InlineData("v1.0.25", "bilinmiyor", 0)]
    [InlineData("v1.0.25-beta", "1.0.22+abc", 3)]
    public void Counts_releases_behind(string latest, string current, int expected) =>
        Assert.Equal(expected, UpdatePolicy.ReleasesBehind(latest, current));

    [Fact]
    public void Forces_only_three_or_more_behind()
    {
        Assert.False(UpdatePolicy.MustUpdate("v1.0.25", "1.0.23"));
        Assert.True(UpdatePolicy.MustUpdate("v1.0.25", "1.0.22"));
        Assert.True(UpdatePolicy.MustUpdate("v1.0.25", "1.0.0"));
    }
}
