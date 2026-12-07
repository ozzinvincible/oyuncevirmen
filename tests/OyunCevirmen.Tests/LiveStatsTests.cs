using OyunCevirmen.Core.Pipeline;
using OyunCevirmen.Core.Translation;
using Xunit;

namespace OyunCevirmen.Tests;

public class LiveStatsTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 22, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Empty_snapshot_is_zero()
    {
        var s = new LiveStats().Snapshot(Now);
        Assert.Equal(0, s.LinesPerMinute);
        Assert.Equal(0, s.ReadyPercent);
        Assert.Null(s.AverageSeconds);
        Assert.Equal(12, s.Buckets.Count);
        Assert.All(s.Buckets, b => Assert.Equal(0, b));
    }

    [Fact]
    public void Counts_only_last_minute()
    {
        var st = new LiveStats();
        st.Record(TranslationOrigin.Quality, TimeSpan.FromSeconds(1), Now.AddSeconds(-70));
        st.Record(TranslationOrigin.Quality, TimeSpan.FromSeconds(1), Now.AddSeconds(-10));
        Assert.Equal(1, st.Snapshot(Now).LinesPerMinute);
    }

    [Fact]
    public void Ready_percent_counts_pack_and_cache()
    {
        var st = new LiveStats();
        st.Record(TranslationOrigin.Pack, TimeSpan.Zero, Now);
        st.Record(TranslationOrigin.Cache, TimeSpan.Zero, Now);
        st.Record(TranslationOrigin.Fast, TimeSpan.Zero, Now);
        st.Record(TranslationOrigin.Quality, TimeSpan.Zero, Now);
        Assert.Equal(50, st.Snapshot(Now).ReadyPercent);
    }

    [Fact]
    public void Average_seconds_over_last_minute()
    {
        var st = new LiveStats();
        st.Record(TranslationOrigin.Quality, TimeSpan.FromSeconds(0.2), Now.AddSeconds(-5));
        st.Record(TranslationOrigin.Quality, TimeSpan.FromSeconds(0.6), Now.AddSeconds(-1));
        Assert.Equal(0.4, st.Snapshot(Now).AverageSeconds!.Value, 3);
    }

    [Fact]
    public void Buckets_has_twelve_slots()
    {
        var st = new LiveStats();
        st.Record(TranslationOrigin.Quality, TimeSpan.Zero, Now.AddSeconds(-3));
        st.Record(TranslationOrigin.Quality, TimeSpan.Zero, Now.AddSeconds(-58));
        var b = st.Snapshot(Now).Buckets;
        Assert.Equal(1, b[^1]);
        Assert.Equal(1, b[0]);
        Assert.Equal(2, b.Sum());
    }

    [Fact]
    public void Reset_clears_everything()
    {
        var st = new LiveStats();
        st.Record(TranslationOrigin.Quality, TimeSpan.Zero, Now);
        st.Reset();
        Assert.Equal(0, st.Snapshot(Now).LinesPerMinute);
    }
}
