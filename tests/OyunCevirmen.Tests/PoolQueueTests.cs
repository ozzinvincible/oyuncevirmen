using OyunCevirmen.Core.Translation;
using Xunit;

namespace OyunCevirmen.Tests;

public class PoolQueueTests
{
    [Fact]
    public void QueuesDialogueWithoutSpeaker()
    {
        var q = new PoolQueue();
        Assert.True(q.Add("gta-6", "Lucia: We need to get out of here before the cops show up."));
        var batch = q.Take();
        Assert.NotNull(batch);
        Assert.Equal("gta-6", batch!.Value.Game);
        Assert.Equal("We need to get out of here before the cops show up.", Assert.Single(batch.Value.Lines));
        Assert.Null(q.Take());
    }

    [Fact]
    public void SameLineOncePerSession()
    {
        var q = new PoolQueue();
        Assert.True(q.Add("gta-6", "Where did you put the money, Jason?"));
        Assert.False(q.Add("gta-6", "where did you put the MONEY Jason"));
        Assert.True(q.Add("red-dead-redemption-2", "Where did you put the money, Jason?"));
        Assert.Equal(2, q.Count);
    }

    [Theory]
    [InlineData("Go!")]
    [InlineData("Press X")]
    [InlineData("xqzt brrrk vvnm plq")]
    public void RejectsShortOrJunk(string line) => Assert.False(new PoolQueue().Add("gta-6", line));

    [Fact]
    public void BatchesOfFifty()
    {
        var q = new PoolQueue();
        for (int i = 0; i < 120; i++) q.Add("gta-6", $"This is dialogue line number {i} in the game.");
        Assert.Equal(50, q.Take()!.Value.Lines.Count);
        Assert.Equal(50, q.Take()!.Value.Lines.Count);
        var last = q.Take()!.Value;
        Assert.Equal(20, last.Lines.Count);
        q.Return(last.Game, last.Lines);
        Assert.Equal(20, q.Count);
    }
}
