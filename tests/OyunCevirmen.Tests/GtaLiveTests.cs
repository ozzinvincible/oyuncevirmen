using OyunCevirmen.Core.Pipeline;
using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Text;
using OyunCevirmen.Core.Translation;
using Xunit;

namespace OyunCevirmen.Tests;

/// <summary>GTA 6 canlı oturumunda (PS5, 2026-12-09) görülen okumalarla.</summary>
public class GtaLiveTests
{
    [Theory]
    [InlineData("Dre'Quan: Y'all wanna be great or what?", "Dre'Quan", "Y'all wanna be great or what?")]
    [InlineData("Bae-Luxe: Higher! Go higher!", "Bae-Luxe", "Higher! Go higher!")]
    [InlineData("Lucia: Yeah, I-I think so.", "Lucia", "Yeah, I-I think so.")]
    [InlineData("ARTHUR: Let's go.", "ARTHUR", "Let's go.")]
    public void Title_case_speaker_is_split(string line, string name, string body)
    {
        var (n, b) = Speaker.Split(line);
        Assert.Equal(name, n);
        Assert.Equal(body, b);
    }

    [Theory]
    [InlineData("Objective: Photograph the Dimez.")]
    [InlineData("Note: this cannot be undone.")]
    [InlineData("Here's the thing: we're late.")]
    [InlineData("Remember: stay low.")]
    public void Ordinary_colon_lines_have_no_speaker(string line) => Assert.Null(Speaker.Split(line).Name);

    [Theory]
    [InlineData("tin m")]
    [InlineData("æ iffi")]
    [InlineData("eiäiii 111 l ar l")]
    [InlineData("Kiitäiii Eli 1")]
    [InlineData("Php!oqcaDh the")]
    public void Ocr_junk_is_recognized(string text) => Assert.True(OcrCleaner.LooksLikeJunk(text));

    [Theory]
    [InlineData("Lean!")]
    [InlineData("Photographer.")]
    [InlineData("Hmm.")]
    [InlineData("St. Denis")]
    [InlineData("HP 100")]
    [InlineData("Roxy: Okay, okay...")]
    [InlineData("A'ight.")]
    public void Real_short_text_is_not_junk(string text) => Assert.False(OcrCleaner.LooksLikeJunk(text));

    [Theory]
    [InlineData("Dre'Quan: Ve hepiniz eeeeeeeeeeeeeeeeeeeeeeeeeeee", true)]
    [InlineData("Hadi hadi hadi hadi hadi gidelim", true)]
    [InlineData("Bae-Luxe: Daha yükseğe! Daha yükseğe!", false)]
    [InlineData("Bekle...... tamam.", false)]
    [InlineData("Puan: 1000000", false)]
    public void Degenerate_output_is_caught(string text, bool expected) => Assert.Equal(expected, OutputCheck.IsDegenerate(text));

    [Fact]
    public void Garbled_rereads_of_sent_subtitle_are_not_retranslated()
    {
        var st = new SubtitleStabilizer();
        const string first = "Dre'Quan: And y'all gonna see hen th romot r get h re";
        st.Feed(first);
        Assert.Equal(StabilizerKind.Translate, st.Feed(first).Kind);
        // Sonraki karelerde aynı altyazının başka bozuk okumaları (gerçek oturumdan); her biri iki kare sürer.
        // Eskiden her biri ayrı çevrildi (6 kez). Şimdi en çok bir kez, tertemiz görünen okumaya geçilir.
        int sent = 0;
        foreach (var v in new[]
                 {
                     "Dre'Quan: And y'all gonna seey en the pr moter get ere",
                     "Dre'Quan: And y'all gonna se when theaomoter efhere",
                     "Dre'Quan: And y'all gonna ee when e promot r geihere",
                     "Dre'Quan: And y'all gonna see when e promo er getj",
                     "Dre'Quan: And y'all gonna ee when t e promot get here",
                 })
        {
            if (st.Feed(v).Kind == StabilizerKind.Translate) sent++;
            if (st.Feed(v).Kind == StabilizerKind.Translate) sent++;
        }
        Assert.True(sent <= 1, $"{sent} kez yeniden çevrildi");
    }

    [Fact]
    public void Cleaner_reread_replaces_garbled_one()
    {
        var st = new SubtitleStabilizer();
        const string garbled = "Dre'Quan: I'm sayin' you ju tc n t ru tugréat ss";
        st.Feed(garbled);
        Assert.Equal(StabilizerKind.Translate, st.Feed(garbled).Kind);
        const string clean = "Dre'Quan: I'm sayin' you just can't rush greatness.";
        var a = st.Feed(clean);
        Assert.Equal(StabilizerKind.Translate, a.Kind);
        Assert.Equal(clean, a.Text);
        Assert.Equal(StabilizerKind.None, st.Feed(clean).Kind);
    }

    [Fact]
    public void Next_line_of_same_speaker_is_still_translated()
    {
        var st = new SubtitleStabilizer();
        st.Feed("Dre'Quan: First, the setup's gotta be right.");
        st.Feed("Dre'Quan: First, the setup's gotta be right.");
        var a = st.Feed("Dre'Quan: When the lighting's perfect, that's when we take off.");
        Assert.Equal(StabilizerKind.Translate, a.Kind);
    }

    [Fact]
    public void Mission_text_below_dialogue_is_dropped()
    {
        var lines = new List<OcrLine>
        {
            new("Dre'Quan: Roxy, show 'em how we gettin' to the bag. Hold up", new TextBox(0.2, 0.80, 0.8, 0.83)),
            new("the briefcase.", new TextBox(0.4, 0.835, 0.6, 0.865)),
            new("Photograph the Dimez.", new TextBox(0.4, 0.91, 0.6, 0.94)),
        };
        var kept = ScreenGrouper.DropStrayLines(lines);
        Assert.Equal(2, kept.Count);
        Assert.DoesNotContain(kept, l => l.Text.StartsWith("Photograph"));
    }

    [Fact]
    public void Lines_without_speaker_are_kept()
    {
        var lines = new List<OcrLine>
        {
            new("Where are you going?", new TextBox(0.2, 0.80, 0.8, 0.83)),
            new("Photograph the Dimez.", new TextBox(0.4, 0.91, 0.6, 0.94)),
        };
        Assert.Equal(2, ScreenGrouper.DropStrayLines(lines).Count);
    }

    [Fact]
    public void Console_profile_is_created_once()
    {
        var s = new AppSettings();
        var a = GameDetection.EnsureConsoleProfile(s);
        var b = GameDetection.EnsureConsoleProfile(s);
        Assert.Same(a, b);
        Assert.Equal("PS5", a.Name);
        Assert.Single(s.Profiles, p => p.Id == GameDetection.ConsoleProfileId);
        Assert.True(GameDetection.IsConsoleStreamer("chiaki-ng"));
        Assert.False(GameDetection.IsConsoleStreamer("chrome"));
    }

    [Fact]
    public void Timing_summary_comes_once_per_interval()
    {
        var t0 = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        var t = new LiveTiming(TimeSpan.FromSeconds(60), t0);
        t.AddRead(TimeSpan.FromMilliseconds(40));
        t.AddRead(TimeSpan.FromMilliseconds(60));
        t.AddTranslation(TimeSpan.FromMilliseconds(500), fromCache: false);
        t.AddTranslation(TimeSpan.FromMilliseconds(10), fromCache: true);
        Assert.Null(t.TakeSummary(t0.AddSeconds(30)));
        var sum = t.TakeSummary(t0.AddSeconds(61));
        Assert.NotNull(sum);
        Assert.Contains("okuma 2 kez, ort. 50 ms", sum);
        Assert.Contains("2 satır çevrildi", sum);
        Assert.Contains("1 önbellekten", sum);
        Assert.Null(t.TakeSummary(t0.AddSeconds(130)));
    }
}
