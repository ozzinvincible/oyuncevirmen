using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.Tests;

public class SpeakerColorTests
{
    private static SubtitleStyle Empty()
    {
        var st = new SubtitleStyle();
        st.SpeakerColors.Clear();
        return st;
    }

    [Fact]
    public void Default_list_has_gta6_characters_with_fixed_colors()
    {
        var st = new SubtitleStyle();
        Assert.Equal(["Local", "Driver", "Tourist", "Lucia", "Jason"], st.SpeakerColors.Keys);
        Assert.Equal(SpeakerPalette.Colors[4], st.SpeakerColors["lucia"]);
        Assert.Equal(SpeakerPalette.Colors[5], st.SpeakerColors["JASON"]);
    }

    [Fact]
    public void New_character_after_defaults_gets_an_unused_color()
    {
        var st = new SubtitleStyle();
        var c = SpeakerPalette.ColorFor(st, "Cal");
        Assert.DoesNotContain(c, st.SpeakerColors.Where(kv => kv.Key != "Cal").Select(kv => kv.Value));
    }

    [Fact]
    public void Saved_list_replaces_defaults()
    {
        var st = System.Text.Json.JsonSerializer.Deserialize<SubtitleStyle>("{\"SpeakerColors\":{\"Boone\":\"#5AB0FF\"}}")!;
        Assert.Equal(["Boone"], st.SpeakerColors.Keys);
    }

    [Fact]
    public void Remove_deletes_character()
    {
        var st = new SubtitleStyle();
        SpeakerPalette.Remove(st, "lucia");
        Assert.False(st.SpeakerColors.ContainsKey("Lucia"));
    }

    [Fact]
    public void New_characters_get_palette_colors_in_order()
    {
        var st = Empty();
        Assert.Equal(SpeakerPalette.Colors[0], SpeakerPalette.ColorFor(st, "Local"));
        Assert.Equal(SpeakerPalette.Colors[1], SpeakerPalette.ColorFor(st, "Driver"));
        Assert.Equal(SpeakerPalette.Colors[2], SpeakerPalette.ColorFor(st, "Tourist"));
    }

    [Fact]
    public void Same_character_keeps_its_color_regardless_of_case()
    {
        var st = Empty();
        var c = SpeakerPalette.ColorFor(st, "Lucia");
        SpeakerPalette.ColorFor(st, "Jason");
        Assert.Equal(c, SpeakerPalette.ColorFor(st, "LUCIA"));
        Assert.Equal(2, st.SpeakerColors.Count);
    }

    [Fact]
    public void Palette_wraps_after_eight_characters()
    {
        var st = Empty();
        for (int i = 0; i < 8; i++) SpeakerPalette.ColorFor(st, "Ad" + i);
        Assert.Equal(SpeakerPalette.Colors[0], SpeakerPalette.ColorFor(st, "Dokuzuncu"));
    }

    [Fact]
    public void User_chosen_color_is_kept()
    {
        var st = Empty();
        SpeakerPalette.ColorFor(st, "Jason");
        SpeakerPalette.Set(st, "Jason", SpeakerPalette.Colors[5]);
        Assert.Equal(SpeakerPalette.Colors[5], SpeakerPalette.ColorFor(st, "jason"));
    }

    [Theory]
    [InlineData(SpeakerColorMode.SameAsText, null)]
    [InlineData(SpeakerColorMode.Single, "#123456")]
    public void Name_color_follows_mode(SpeakerColorMode mode, string? expected)
    {
        var st = new SubtitleStyle { SpeakerMode = mode, SpeakerColor = "#123456" };
        Assert.Equal(expected, SpeakerPalette.NameColor(st, "Lucia"));
    }

    [Fact]
    public void Per_character_and_whole_line_modes_use_character_color()
    {
        var st = new SubtitleStyle { SpeakerMode = SpeakerColorMode.PerCharacter };
        Assert.Equal(SpeakerPalette.Colors[4], SpeakerPalette.NameColor(st, "Lucia"));
        st.SpeakerMode = SpeakerColorMode.WholeLine;
        Assert.Equal(SpeakerPalette.Colors[4], SpeakerPalette.NameColor(st, "Lucia"));
    }

    [Fact]
    public void Old_setting_without_speaker_color_maps_to_same_as_text()
    {
        var st = System.Text.Json.JsonSerializer.Deserialize<SubtitleStyle>("{\"ColorSpeaker\":false}")!;
        Assert.Equal(SpeakerColorMode.SameAsText, st.SpeakerMode);
        Assert.False(st.ColorSpeaker);
    }

    [Fact]
    public void Preview_sample_name_is_not_stored()
    {
        var st = Empty();
        Assert.Equal(SpeakerPalette.Colors[0], SpeakerPalette.ColorFor(st, SpeakerPalette.SampleName));
        Assert.Empty(st.SpeakerColors);
    }

    [Fact]
    public void Clone_copies_speaker_colors_independently()
    {
        var st = Empty();
        SpeakerPalette.ColorFor(st, "Lucia");
        var copy = st.Clone();
        SpeakerPalette.ColorFor(copy, "Jason");
        Assert.Single(st.SpeakerColors);
    }
}
