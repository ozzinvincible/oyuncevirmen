using OyunCevirmen.Core.Settings;
using OyunCevirmen.Core.Pipeline;
using OyunCevirmen.Core.Text;
using Xunit;

namespace OyunCevirmen.Tests;

public class PanelFinderTests
{
    private const int W = 400, H = 300;

    /// <summary>Sentetik BGRA kare: dikey gradyan sahne, isteğe bağlı düz panel (ve kenar çizgisi), beyaz yazı blokları.</summary>
    private static byte[] Img((int x0, int y0, int x1, int y1)? panel, uint panelColor, (int x0, int y0, int x1, int y1)[] texts, uint? border = null)
    {
        var px = new byte[W * H * 4];
        void Set(int x, int y, uint c)
        {
            int i = (y * W + x) * 4;
            px[i] = (byte)c; px[i + 1] = (byte)(c >> 8); px[i + 2] = (byte)(c >> 16); px[i + 3] = 255;
        }
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                // Hareketli sahne: yatay ve dikey değişen renk + ince desen.
                byte r = (byte)(60 + y * 150 / H), g = (byte)(40 + x * 120 / W), b = (byte)(((x / 7 + y / 5) % 2) * 50 + 90);
                Set(x, y, (uint)(r << 16 | g << 8 | b));
            }
        if (panel is { } p)
        {
            for (int y = p.y0; y < p.y1; y++)
                for (int x = p.x0; x < p.x1; x++)
                {
                    bool edge = border is not null && (x < p.x0 + 2 || x >= p.x1 - 2 || y < p.y0 + 2 || y >= p.y1 - 2);
                    Set(x, y, edge ? border!.Value : panelColor);
                }
        }
        foreach (var t in texts)
            for (int y = t.y0; y < t.y1; y++)
                for (int x = t.x0; x < t.x1; x++)
                    if ((x / 3 + y / 4) % 3 != 0) Set(x, y, 0xFFFFFF); // harf benzeri desen
        return px;
    }

    private static TextBox Box(int x0, int y0, int x1, int y1) => new(x0 / (double)W, y0 / (double)H, x1 / (double)W, y1 / (double)H);
    private static readonly TextBox All = new(0, 0, 1, 1);

    private static void Near(TextBox actual, int x0, int y0, int x1, int y1, int tol = 4)
    {
        Assert.InRange(actual.Left * W, x0 - tol, x0 + tol);
        Assert.InRange(actual.Top * H, y0 - tol, y0 + tol);
        Assert.InRange(actual.Right * W, x1 - tol, x1 + tol);
        Assert.InRange(actual.Bottom * H, y1 - tol, y1 + tol);
    }

    [Fact]
    public void Flat_panel_is_found_to_its_edges()
    {
        var img = Img((40, 180, 360, 280), 0x101418, new[] { (60, 200, 300, 220), (60, 228, 260, 248) });
        var r = PanelFinder.Find(img, W, H, Box(60, 200, 300, 248), All);
        Assert.True(r.Found);
        Near(r.Panel, 40, 180, 360, 280);
        Assert.InRange((int)((r.Background >> 16) & 0xFF), 0x10 - 6, 0x10 + 6);
        Assert.InRange((int)(r.Background & 0xFF), 0x18 - 6, 0x18 + 6);
    }

    [Fact]
    public void Panel_border_line_is_included()
    {
        var img = Img((40, 180, 360, 280), 0x101418, new[] { (60, 200, 300, 248) }, border: 0xB0B0B0);
        var r = PanelFinder.Find(img, W, H, Box(60, 200, 300, 248), All);
        Assert.True(r.Found);
        Near(r.Panel, 40, 180, 360, 280);
    }

    [Fact]
    public void Text_over_scene_returns_text_box_with_pad()
    {
        var img = Img(null, 0, new[] { (100, 200, 300, 230) });
        var text = Box(100, 200, 300, 230);
        var r = PanelFinder.Find(img, W, H, text, All);
        Assert.False(r.Found);
        // Yazı kutusu + en çok satır yüksekliğinin yarısı kadar pay.
        Assert.True(r.Panel.Left <= text.Left && r.Panel.Right >= text.Right && r.Panel.Top <= text.Top && r.Panel.Bottom >= text.Bottom);
        Assert.True(r.Panel.Height <= text.Height * 2 + 1e-9);
    }

    [Fact]
    public void Text_over_scene_at_4k_gets_pad_for_glyph_edges()
    {
        // Videodaki hata: 4K'da sahne üstündeki iki satırlık yazıya en çok 10 px pay kalıyor, harf tepeleri açıkta.
        const int w = 3840, h = 2160;
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                px[i] = (byte)((x / 9 + y / 7) % 2 * 120); px[i + 1] = (byte)(y % 251); px[i + 2] = (byte)(x % 241); px[i + 3] = 255;
            }
        var text = new TextBox(1000 / (double)w, 1800 / (double)h, 2800 / (double)w, 1910 / (double)h);
        var r = PanelFinder.Find(px, w, h, text, All);
        Assert.False(r.Found);
        Assert.True((text.Top - r.Panel.Top) * h >= 24, $"üst pay {(text.Top - r.Panel.Top) * h:0} px");
        Assert.True((r.Panel.Bottom - text.Bottom) * h >= 24);
        Assert.True((text.Left - r.Panel.Left) * w >= 24);
    }

    [Fact]
    public void Never_exceeds_limit()
    {
        var img = Img((20, 100, 380, 290), 0x101418, new[] { (60, 200, 300, 248) });
        var limit = new TextBox(0, 0.5, 1, 1);
        var r = PanelFinder.Find(img, W, H, Box(60, 200, 300, 248), limit);
        Assert.True(r.Panel.Top >= limit.Top - 1e-9 && r.Panel.Bottom <= limit.Bottom + 1e-9);
        Assert.True(r.Panel.Left >= limit.Left - 1e-9 && r.Panel.Right <= limit.Right + 1e-9);
    }
}

public class PackLooseTests
{
    private static OyunCevirmen.Core.Translation.PackLibrary Load(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), $"oc-loose-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        try
        {
            var lib = new OyunCevirmen.Core.Translation.PackLibrary();
            lib.Load(path);
            return lib;
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void LooseKey_folds_ocr_confusions()
    {
        var K = OyunCevirmen.Core.Translation.PackLibrary.LooseKey;
        Assert.Equal(K("I'll be there, Arthur."), K("l'll be there Arthur"));
        Assert.Equal(K("rn"), K("m"));
        Assert.Equal(K("0"), K("O"));
    }

    [Fact]
    public void Lookup_finds_line_with_ocr_error()
    {
        var lib = Load("""{"format":"oyuncevirmen-1","title":"t","entries":{"I'll be there in a minute, Arthur.":"Bir dakikaya oradayım, Arthur."}}""");
        Assert.Equal("Bir dakikaya oradayım, Arthur.", lib.Lookup("l'll be there in a minute Arthur"));
        Assert.Equal("Bir dakikaya oradayım, Arthur.", lib.Lookup("I'll be there in a rninute, Arthur."));
    }

    [Fact]
    public void Short_lines_do_not_match_loosely()
    {
        var lib = Load("""{"Map":"Harita"}""");
        Assert.Equal("Harita", lib.Lookup("Map"));
        Assert.Null(lib.Lookup("Mop"));
        Assert.Null(lib.Lookup("Ma p"));
    }

    [Fact]
    public void Hashed_pack_finds_ocr_variants()
    {
        // Kullanıcıların yamaları (GameTranslator biçimi) anahtarları şifreli tutar: okunan metnin olası düzeltmeleri denenir.
        var key = OyunCevirmen.Core.Translation.PackLibrary.HashKey("I'll be there in a minute, Arthur.");
        var lib = Load("{\"format\":2,\"title\":\"t\",\"entries\":{\"" + key + "\":\"Bir dakikaya oradayım.\"}}");
        Assert.Equal("Bir dakikaya oradayım.", lib.Lookup("I'll be there in a minute, Arthur."));
        Assert.Equal("Bir dakikaya oradayım.", lib.Lookup("l'll be there in a minute Arthur"));
        Assert.Equal("Bir dakikaya oradayım.", lib.Lookup("I'll be there in a rninute, Arthur."));
        Assert.Equal("Bir dakikaya oradayım.", lib.Lookup("ARTHUR: l'll be there in a rninute, Arthur.") is { } t && t.EndsWith("Bir dakikaya oradayım.") ? "Bir dakikaya oradayım." : null);
    }

    [Fact]
    public void Ocr_variants_are_capped_and_include_original()
    {
        var v = OyunCevirmen.Core.Translation.PackLibrary.OcrVariants("ill kill all the little lilies in illinois").ToList();
        Assert.Contains("ill kill all the little lilies in illinois", v);
        Assert.True(v.Count <= 64);
    }
}

public class RegionLearnerTests
{
    private static readonly DateTime T0 = new(2026, 12, 9, 12, 0, 0);
    private static TextGroup G(string text, double l = 0.25, double t = 0.80, double r = 0.75, double b = 0.88) =>
        new(new[] { text }, new TextBox(l, t, r, b), 0.03);

    [Fact]
    public void Locks_after_two_different_subtitles_in_same_area()
    {
        var learner = new OyunCevirmen.Core.Pipeline.RegionLearner();
        Assert.Null(learner.Feed(new[] { G("We need to get to the wagon before dark.") }, T0));
        var box = learner.Feed(new[] { G("Lucia: I told you this would happen, man.", 0.28, 0.82, 0.70, 0.90) }, T0.AddSeconds(3));
        Assert.NotNull(box);
        var b = box!.Value;
        Assert.True(b.Left <= 0.25 - 0.02 + 1e-9 && b.Right >= 0.75 + 0.02 - 1e-9);
        Assert.True(b.Top <= 0.80 - 0.02 + 1e-9 && b.Bottom >= 0.90 + 0.02 - 1e-9);
    }

    [Fact]
    public void Same_subtitle_twice_does_not_lock()
    {
        var learner = new OyunCevirmen.Core.Pipeline.RegionLearner();
        Assert.Null(learner.Feed(new[] { G("We need to get to the wagon before dark.") }, T0));
        Assert.Null(learner.Feed(new[] { G("We need to get to the wagon before dark.") }, T0.AddSeconds(1)));
    }

    [Fact]
    public void Menu_text_is_ignored()
    {
        var learner = new OyunCevirmen.Core.Pipeline.RegionLearner();
        Assert.Null(learner.Feed(new[] { new TextGroup(new[] { "Inventory", "Map", "Quests" }, new TextBox(0.3, 0.8, 0.7, 0.9), 0.03) }, T0));
        Assert.Null(learner.Feed(new[] { new TextGroup(new[] { "Settings", "Quit" }, new TextBox(0.3, 0.8, 0.7, 0.9), 0.03) }, T0.AddSeconds(2)));
    }

    [Fact]
    public void Upper_half_ignored()
    {
        var learner = new OyunCevirmen.Core.Pipeline.RegionLearner();
        Assert.Null(learner.Feed(new[] { G("We need to get to the wagon before dark.", 0.2, 0.1, 0.8, 0.2) }, T0));
        Assert.Null(learner.Feed(new[] { G("Lucia: I told you this would happen, man.", 0.2, 0.1, 0.8, 0.2) }, T0.AddSeconds(2)));
    }

    [Fact]
    public void Different_areas_do_not_lock()
    {
        var learner = new OyunCevirmen.Core.Pipeline.RegionLearner();
        Assert.Null(learner.Feed(new[] { G("We need to get to the wagon before dark.", 0.02, 0.55, 0.30, 0.62) }, T0));
        Assert.Null(learner.Feed(new[] { G("Lucia: I told you this would happen, man.", 0.60, 0.88, 0.98, 0.95) }, T0.AddSeconds(2)));
    }

    [Fact]
    public void Idle_after_60_seconds_without_subtitle()
    {
        var learner = new OyunCevirmen.Core.Pipeline.RegionLearner();
        learner.Feed(new[] { G("We need to get to the wagon before dark.") }, T0);
        Assert.False(learner.Idle(T0.AddSeconds(59)));
        learner.Feed(Array.Empty<TextGroup>(), T0.AddSeconds(30));
        Assert.True(learner.Idle(T0.AddSeconds(61)));
        learner.Feed(new[] { G("Another line of dialogue here, partner.") }, T0.AddSeconds(62));
        Assert.False(learner.Idle(T0.AddSeconds(63)));
    }
}

public class CoverSettingsTests
{
    private static SubtitleStyle Preset(string name) => SubtitleStyle.Presets.First(p => p.Name == name).Style;

    [Fact]
    public void Preset_sets_window_font_and_opacity()
    {
        var w = new SubtitleWindowSettings { FontSize = 70, BackgroundOpacity = 85 };
        SubtitleStyle.ApplyWindowLook(Preset("Sinema"), w);
        Assert.Equal(52, w.FontSize);
        Assert.Equal(0, w.BackgroundOpacity);
        SubtitleStyle.ApplyWindowLook(Preset("Koyu bant"), w);
        Assert.Equal(46, w.FontSize);
        Assert.Equal(88, w.BackgroundOpacity);
        SubtitleStyle.ApplyWindowLook(Preset("Klasik sarı"), w);
        Assert.Equal(50, w.FontSize);
        SubtitleStyle.ApplyWindowLook(Preset("Yarı saydam"), w);
        Assert.Equal(46, w.FontSize);
        Assert.Equal(55, w.BackgroundOpacity);
        SubtitleStyle.ApplyWindowLook(Preset("Neon"), w);
        Assert.Equal(48, w.FontSize);
    }

    [Fact]
    public void Ocr_defaults_to_paddle_and_old_windows_setting_moves_once()
    {
        Assert.Equal(OcrEngineKind.Paddle, new AppSettings().Ocr);
        var old = new AppSettings { Version = 4, Ocr = OcrEngineKind.Windows };
        SettingsStore.Migrate(old);
        Assert.Equal(OcrEngineKind.Paddle, old.Ocr);
        old.Ocr = OcrEngineKind.Windows; // kullanıcı sonradan bilerek Windows seçti
        SettingsStore.Migrate(old);
        Assert.Equal(OcrEngineKind.Windows, old.Ocr);
    }

    [Fact]
    public void Old_default_fps_upgrades_once()
    {
        var s = new AppSettings { Version = 3, LiveFps = 4 };
        SettingsStore.Migrate(s);
        Assert.Equal(8, s.LiveFps);
        var custom = new AppSettings { Version = 3, LiveFps = 6 };
        SettingsStore.Migrate(custom);
        Assert.Equal(6, custom.LiveFps);
        s.LiveFps = 4; // kullanıcı sonradan yine 4 seçti
        SettingsStore.Migrate(s);
        Assert.Equal(4, s.LiveFps);
    }

    [Fact]
    public void New_defaults()
    {
        var s = new AppSettings();
        Assert.Equal(8, s.LiveFps);
        Assert.True(s.AutoDetectSubtitle);
        Assert.Equal("Ctrl+Shift+Space", s.HotkeyShowOriginal);
        Assert.False(new GameProfile().AutoOff);
        Assert.False(new GameProfile().RegionAuto);
    }
}

public class OllamaRemovalTests
{
    [Fact]
    public void Old_ollama_settings_move_to_local_model()
    {
        var s = new AppSettings { MainEngine = EngineKind.Ollama, FastEngine = EngineKind.Ollama };
        SettingsStore.Migrate(s);
        Assert.Equal(EngineKind.LocalGpu, s.MainEngine);
        Assert.Equal(EngineKind.MyMemory, s.FastEngine);

        var backupOnly = new AppSettings { MainEngine = EngineKind.Gemini, FastEngine = EngineKind.Ollama };
        SettingsStore.Migrate(backupOnly);
        Assert.Equal(EngineKind.Gemini, backupOnly.MainEngine);
        Assert.Equal(EngineKind.LocalGpu, backupOnly.FastEngine);
    }
}

public class CoverLifecycleTests
{
    private static readonly DateTime T0 = new(2026, 12, 9, 12, 0, 0);

    [Fact]
    public void Cover_shows_on_first_sight()
    {
        var c = new CoverLifecycle();
        Assert.Equal(CoverStep.Show, c.Seen("We need to get to the wagon.", T0));
    }

    [Fact]
    public void Same_text_grows_not_reshows()
    {
        var c = new CoverLifecycle();
        c.Seen("We need to get to the wagon.", T0);
        Assert.Equal(CoverStep.Grow, c.Seen("We need to get to the wagon", T0.AddMilliseconds(125)));
    }

    [Fact]
    public void Typewriter_growth_is_same_subtitle()
    {
        var c = new CoverLifecycle();
        c.Seen("We need to", T0);
        Assert.Equal(CoverStep.Grow, c.Seen("We need to get to", T0.AddMilliseconds(125)));
        Assert.Equal(CoverStep.Grow, c.Seen("We need to get to the wagon.", T0.AddMilliseconds(250)));
        Assert.Equal(CoverStep.Show, c.Seen("Lucia: Hold on, I'm coming.", T0.AddMilliseconds(375)));
    }

    [Fact]
    public void Empty_text_is_none()
    {
        var c = new CoverLifecycle();
        Assert.Equal(CoverStep.None, c.Seen("   ", T0));
    }

    [Fact]
    public void Gone_before_translation_clears_after_short_absence()
    {
        var c = new CoverLifecycle();
        c.Seen("We need to get to the wagon.", T0);
        Assert.False(c.Gone(T0.AddMilliseconds(125)));   // tek karelik okuma kaçağı: örtü kalır
        Assert.True(c.Gone(T0.AddMilliseconds(600)));
        Assert.Equal(CoverStep.Show, c.Seen("We need to get to the wagon.", T0.AddSeconds(1)));
    }

    [Fact]
    public void Single_missed_read_keeps_same_subtitle()
    {
        // Videodaki hata: OCR bir karede yazıyı kaçırınca örtü kalkıyor, sonra "…" ile yeniden çiziliyordu.
        var c = new CoverLifecycle();
        c.Seen("Something made you smile earlier, when we passed the florist.", T0);
        c.Translated(T0.AddMilliseconds(500));
        Assert.False(c.Gone(T0.AddMilliseconds(625)));
        Assert.Equal(CoverStep.Grow, c.Seen("Something made you smile earlier, when we passed the florist.", T0.AddMilliseconds(750)));
    }

    [Fact]
    public void Cover_is_kept_while_text_was_seen_recently()
    {
        // Videodaki hata: sahne üstündeki yazı art arda 3 kare okunamayınca Türkçe silinip İngilizce açığa çıkıyordu.
        Assert.True(CoverLifecycle.SeenRecently(T0.AddMilliseconds(900), T0));
        Assert.False(CoverLifecycle.SeenRecently(T0.AddMilliseconds(1600), T0));
    }

    [Theory]
    [InlineData("Something made you smile earlier, when we passed th florist.")]
    [InlineData("Something made you smiie earlier, when we passed the")]
    [InlineData("florist.")]
    [InlineData("Somethinq made vou smile earlier when we passed the florist")]
    public void Ocr_noise_is_same_subtitle(string noisy)
    {
        // Hareketli sahne üstündeki yazı her karede biraz farklı okunur: Türkçe silinip "…" gelmemeli.
        var c = new CoverLifecycle();
        c.Seen("Something made you smile earlier, when we passed the florist.", T0);
        Assert.Equal(CoverStep.Grow, c.Seen(noisy, T0.AddMilliseconds(125)));
    }

    [Fact]
    public void Gone_after_translation_waits()
    {
        var c = new CoverLifecycle();
        c.Seen("We need to get to the wagon.", T0);
        Assert.Equal(TimeSpan.FromMilliseconds(400), c.Translated(T0.AddMilliseconds(400)));
        Assert.False(c.Gone(T0.AddSeconds(2)));
        Assert.Null(c.Translated(T0.AddSeconds(1))); // aynı altyazının ikinci çevirisi ölçülmez
    }

    [Fact]
    public void Latency_average_of_last_20()
    {
        var t = new LiveTiming();
        for (int i = 0; i < 25; i++) t.AddLatency(TimeSpan.FromMilliseconds(i < 5 ? 1000 : 100), TimeSpan.FromMilliseconds(i < 5 ? 5000 : 300));
        var r = t.Recent;
        Assert.Equal(20, r.Count);
        Assert.Equal(100, r.ExposedMs, 3);
        Assert.Equal(300, r.TurkishMs, 3);
        Assert.Equal(0, new LiveTiming().Recent.Count);
    }
}

public class AutoRegionRuleTests
{
    private static readonly TimeSpan Recent = TimeSpan.FromSeconds(5), Long = TimeSpan.FromSeconds(90);

    [Fact]
    public void Fresh_install_searches()
    {
        Assert.True(RegionLearner.ShouldSearch(new AppSettings(), Recent));
    }

    [Fact]
    public void Old_manual_global_region_is_kept()
    {
        // Önceki sürümde "Genel" profilde alanı elle çizen kullanıcı: o alan ezilmemeli.
        var s = new AppSettings { Region = new TextBox(0.1, 0.6, 0.9, 0.9) };
        Assert.False(RegionLearner.ShouldSearch(s, Long));
    }

    [Fact]
    public void Old_manual_profile_region_is_kept()
    {
        var s = new AppSettings();
        s.ActiveProfile.Region = new TextBox(0.1, 0.6, 0.9, 0.9);
        Assert.False(RegionLearner.ShouldSearch(s, Long));
    }

    [Fact]
    public void Auto_region_researches_only_after_idle()
    {
        var s = new AppSettings();
        s.ActiveProfile.Region = new TextBox(0.1, 0.6, 0.9, 0.9);
        s.ActiveProfile.RegionAuto = true;
        Assert.False(RegionLearner.ShouldSearch(s, Recent));
        Assert.True(RegionLearner.ShouldSearch(s, Long));
    }

    [Fact]
    public void Off_switch_and_manual_mark_stop_search()
    {
        Assert.False(RegionLearner.ShouldSearch(new AppSettings { AutoDetectSubtitle = false }, Recent));
        var s = new AppSettings();
        s.ActiveProfile.AutoOff = true;
        Assert.False(RegionLearner.ShouldSearch(s, Recent));
    }
}
