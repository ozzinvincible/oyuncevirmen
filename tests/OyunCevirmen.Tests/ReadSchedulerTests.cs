using OyunCevirmen.Core.Pipeline;

namespace OyunCevirmen.Tests;

public class ReadSchedulerTests
{
    private static byte[] Sig(byte v) => Enumerable.Repeat(v, 64).ToArray();

    [Fact]
    public void First_frame_is_read()
    {
        var s = new ReadScheduler(threshold: 12, maxReuse: 100);
        Assert.True(s.ShouldRead(Sig(10)));
    }

    [Fact]
    public void Identical_frames_reuse_last_read()
    {
        var s = new ReadScheduler(threshold: 12, maxReuse: 100);
        s.ShouldRead(Sig(10));
        Assert.False(s.ShouldRead(Sig(10)));
        Assert.False(s.ShouldRead(Sig(10)));
    }

    [Fact]
    public void Slowly_appearing_text_is_compared_to_last_read_frame()
    {
        // Her kare bir öncekinden eşiğin altında farklı, ama son okunan kareden toplamda eşiğin üstünde.
        var s = new ReadScheduler(threshold: 12, maxReuse: 100);
        Assert.True(s.ShouldRead(Sig(10)));
        Assert.False(s.ShouldRead(Sig(15)));
        Assert.False(s.ShouldRead(Sig(20)));
        Assert.True(s.ShouldRead(Sig(25)));
    }

    [Fact]
    public void After_a_change_small_further_changes_are_read_twice()
    {
        // Yazı belirmeye devam ediyor: değişimden sonraki iki karede küçük fark da okunur, sonra normal eşik.
        var s = new ReadScheduler(threshold: 12, maxReuse: 100);
        s.ShouldRead(Sig(10));
        Assert.True(s.ShouldRead(Sig(40)));   // büyük değişim
        Assert.True(s.ShouldRead(Sig(46)));   // küçük ama okunur (1. ek okuma)
        Assert.True(s.ShouldRead(Sig(52)));   // küçük ama okunur (2. ek okuma)
        Assert.False(s.ShouldRead(Sig(58)));  // ek okumalar bitti, normal eşik
    }

    [Fact]
    public void Follow_up_reads_skip_identical_frames()
    {
        var s = new ReadScheduler(threshold: 12, maxReuse: 100);
        s.ShouldRead(Sig(10));
        Assert.True(s.ShouldRead(Sig(40)));
        Assert.False(s.ShouldRead(Sig(40)));
    }

    [Fact]
    public void Unchanged_frame_is_reread_after_max_reuse()
    {
        var s = new ReadScheduler(threshold: 12, maxReuse: 2);
        s.ShouldRead(Sig(10));
        Assert.False(s.ShouldRead(Sig(10)));
        Assert.False(s.ShouldRead(Sig(10)));
        Assert.True(s.ShouldRead(Sig(10)));
    }
}
