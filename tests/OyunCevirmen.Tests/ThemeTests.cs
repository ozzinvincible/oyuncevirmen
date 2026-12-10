using OyunCevirmen.Core.Settings;
using Xunit;

namespace OyunCevirmen.Tests;

public class ThemeTests
{
    [Fact]
    public void Has_eight_presets_with_one_light()
    {
        Assert.Equal(new[] { "siyah", "beyaz", "gta6", "cyberpunk", "codmw4", "rdr2", "eldenring", "deathstranding" }, Themes.All.Select(t => t.Id).ToArray());
        Assert.Equal(new[] { "GTA 6", "Cyberpunk", "COD MW4", "RDR2", "Elden Ring", "Death Stranding" }, Themes.All.Skip(2).Select(t => t.Name).ToArray());
        Assert.Single(Themes.All, t => t.Light);
        Assert.All(Themes.All, t => Assert.All(Themes.Slots, s => Assert.NotNull(Themes.Normalize(t.Get(s.Slot)))));
        // Oyun temalarının hepsinde arka plan görseli var; Siyah ve Beyaz'da yok.
        Assert.All(Themes.All.Skip(2), t => Assert.True(Themes.HasWallpaper(t.Id), t.Id));
        Assert.False(Themes.HasWallpaper("siyah"));
        Assert.False(Themes.HasWallpaper("beyaz"));
    }

    [Fact]
    public void Custom_colors_override_only_valid_slots()
    {
        var s = new ThemeSettings { Preset = "gta6", Custom = { ["Accent"] = "abc", ["Bg"] = "zzz", ["Text"] = "" } };
        var p = Themes.Resolve(s);
        Assert.Equal("#AABBCC", p.Accent);
        Assert.Equal(Themes.Preset("gta6").Bg, p.Bg);
        Assert.Equal(Themes.Preset("gta6").Text, p.Text);
        Assert.Equal("gta6", p.Id);
    }

    [Fact]
    public void Unknown_preset_falls_back_to_black()
    {
        Assert.Equal("siyah", Themes.Resolve(new ThemeSettings { Preset = "yok" }).Id);
        Assert.Equal("siyah", Themes.Resolve(null).Id);
    }

    [Fact]
    public void Text_on_accent_is_readable()
    {
        Assert.Equal("#0B0D10", Themes.OnColor("#FCEE0A")); // Cyberpunk sarısı üstünde koyu yazı
        Assert.Equal("#FFFFFF", Themes.OnColor("#0E9F7E"));
        Assert.Equal("#808080", Themes.Mix("#000000", "#FFFFFF", 0.5));
    }

    [Fact]
    public void Theme_survives_old_settings_files()
    {
        var path = Path.Combine(Path.GetTempPath(), $"oc-theme-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{\"Version\":3,\"Theme\":null}");
        try
        {
            var s = SettingsStore.Load(path);
            Assert.Equal("siyah", s.Theme.Preset);
            Assert.Empty(s.Theme.Custom);
        }
        finally { File.Delete(path); }
    }
}
