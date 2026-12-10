using OyunCevirmen.Core.Pipeline;

namespace OyunCevirmen.Tests;

public class StabilizerTimingTests
{
    private static readonly DateTime T0 = new(2026, 12, 10, 20, 0, 0, DateTimeKind.Utc);
    private static DateTime At(int ms) => T0.AddMilliseconds(ms);

    [Fact]
    public void Clear_waits_for_time_not_frame_count()
    {
        var st = new SubtitleStabilizer();
        Assert.Equal(StabilizerKind.Translate, st.Feed("Hello there, how are you?", At(0)).Kind);
        Assert.Equal(StabilizerKind.None, st.Feed("", At(100)).Kind);
        Assert.Equal(StabilizerKind.None, st.Feed("", At(300)).Kind);
        Assert.Equal(StabilizerKind.None, st.Feed("", At(500)).Kind);
        Assert.Equal(StabilizerKind.Clear, st.Feed("", At(950)).Kind);
    }

    [Fact]
    public void Slow_reads_clear_after_time_even_with_few_frames()
    {
        var st = new SubtitleStabilizer();
        st.Feed("Hello there, how are you?", At(0));
        Assert.Equal(StabilizerKind.None, st.Feed("", At(600)).Kind);
        Assert.Equal(StabilizerKind.Clear, st.Feed("", At(1500)).Kind);
    }

    [Fact]
    public void Empty_read_on_unchanged_region_keeps_line_up_to_four_seconds()
    {
        // OCR bir karede yazıyı kaçırdı ama bölge değişmedi: altyazı hâlâ ekranda sayılır.
        var st = new SubtitleStabilizer();
        st.Feed("Hello there, how are you?", At(0));
        Assert.Equal(StabilizerKind.None, st.Feed("", At(100), regionUnchanged: true).Kind);
        Assert.Equal(StabilizerKind.None, st.Feed("", At(2000), regionUnchanged: true).Kind);
        Assert.Equal(StabilizerKind.Clear, st.Feed("", At(4200), regionUnchanged: true).Kind);
    }

    [Fact]
    public void Line_returning_soon_after_clear_is_shown_on_first_frame()
    {
        var st = new SubtitleStabilizer();
        Assert.Equal(StabilizerKind.Translate, st.Feed("We need to go now.", At(0)).Kind);
        st.Feed("", At(100));
        Assert.Equal(StabilizerKind.Clear, st.Feed("", At(1000)).Kind);
        // Noktalamasız tek kare normalde beklerdi; az önce kalkan satır geri geldiyse hemen gösterilir.
        var back = st.Feed("We need to go now", At(1600));
        Assert.Equal(StabilizerKind.Translate, back.Kind);
    }

    [Fact]
    public void Line_returning_late_waits_for_confirmation_again()
    {
        var st = new SubtitleStabilizer();
        st.Feed("We need to go now.", At(0));
        st.Feed("", At(100));
        st.Feed("", At(1000));
        Assert.Equal(StabilizerKind.None, st.Feed("We need to go now", At(4000)).Kind);
        Assert.Equal(StabilizerKind.Translate, st.Feed("We need to go now", At(4100)).Kind);
    }
}
