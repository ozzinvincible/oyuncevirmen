using System.Security.Cryptography;
using System.Text;
using OyunCevirmen.Core.RemotePlay;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.Tests;

public class RemotePlayTests
{
    [Fact]
    public void Cfb128_matches_framework_aes_cfb_for_whole_blocks_and_round_trips_partial_ones()
    {
        var crypt = RpCrypt.ForRegistPs5(Enumerable.Range(1, 16).Select(i => (byte)i).ToArray(), 1, 12345678);
        var plain = Encoding.ASCII.GetBytes("Client-Type: abcdefghijklmnopq\r\n"); // 32 bayt
        Assert.Equal(32, plain.Length);
        using var aes = Aes.Create();
        aes.Key = crypt.Bright;
        var expected = aes.EncryptCfb(plain, crypt.GenerateIv(0), PaddingMode.None, 128);
        Assert.Equal(expected, crypt.Encrypt(0, plain));

        var odd = Encoding.ASCII.GetBytes("Np-AccountId: AAECAwQFBgc=\r\n12345");
        Assert.Equal(odd, crypt.Decrypt(0, crypt.Encrypt(0, odd)));
        Assert.NotEqual(crypt.Encrypt(0, odd), crypt.Encrypt(1, odd));
    }

    [Fact]
    public void Pin_changes_only_last_four_key_bytes()
    {
        var amb = new byte[16];
        var a = RpCrypt.ForRegistPs5(amb, 1, 0);
        var b = RpCrypt.ForRegistPs5(amb, 1, 0x01020304);
        Assert.Equal(a.Bright[..12], b.Bright[..12]);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, a.Bright[12..].Zip(b.Bright[12..], (x, y) => (byte)(x ^ y)).ToArray());
    }

    [Fact]
    public void Regist_payload_has_padding_aeropause_and_encrypted_account_header()
    {
        var amb = RandomNumberGenerator.GetBytes(16);
        var account = PsnAuth.AccountIdBytes(0x0102030405060708);
        var (payload, crypt) = Ps5Registration.BuildPayload(amb, account, 87654321);
        Assert.True(payload.Length > 0x1e0);
        Assert.Equal((byte)'A', payload[0]);
        var aero = RpCrypt.AeropausePs5(0x41 >> 3, amb);
        Assert.Equal(aero[8..], payload[0xc7..(0xc7 + 8)]);
        Assert.Equal(aero[..8], payload[0x191..(0x191 + 8)]);
        var inner = Encoding.ASCII.GetString(crypt.Decrypt(0, payload[0x1e0..]));
        Assert.Contains("Np-AccountId: " + Convert.ToBase64String(account), inner);
        var header = Encoding.ASCII.GetString(Ps5Registration.BuildHeader(payload.Length));
        Assert.StartsWith("POST /sie/ps5/rp/sess/rgst HTTP/1.1\r\n", header);
        Assert.Contains($"Content-Length: {payload.Length}\r\n", header);
        Assert.EndsWith("RP-Version: 1.0\r\n\r\n", header);
    }

    [Fact]
    public void Account_id_is_little_endian_user_id()
    {
        Assert.Equal(new byte[] { 8, 7, 6, 5, 4, 3, 2, 1 }, PsnAuth.AccountIdBytes(0x0102030405060708));
    }

    [Fact]
    public void Redirect_code_is_extracted_only_from_sony_redirect()
    {
        Assert.Equal("v3.AbC", PsnAuth.CodeFromRedirect(PsnAuth.RedirectUri + "?code=v3.AbC&cid=1"));
        Assert.Null(PsnAuth.CodeFromRedirect("https://example.com/?code=x"));
        Assert.Null(PsnAuth.CodeFromRedirect(PsnAuth.RedirectUri + "?error=access_denied"));
    }

    [Fact]
    public void Discovery_response_is_parsed()
    {
        var text = "HTTP/1.1 620 Server Standby\nhost-id:D4F7D5326DC3\nhost-type:PS5\nhost-name:Salon\nhost-request-port:997\n" +
                   "device-discovery-protocol-version:00030010\nsystem-version:14400005\n\0";
        var c = Ps5Discovery.Parse(Encoding.UTF8.GetBytes(text), "192.168.1.20");
        Assert.NotNull(c);
        Assert.True(c!.IsPs5);
        Assert.False(c.Awake);
        Assert.Equal("Salon", c.Name);
        Assert.Null(Ps5Discovery.Parse(Encoding.UTF8.GetBytes("SRCH * HTTP/1.1\n"), "x"));
    }

    [Fact]
    public void Regist_result_is_parsed_into_cli_values()
    {
        var body = "AP-Ssid: x\r\nPS5-Mac: D4F7D5326DC3\r\nPS5-RegistKey: 6562616562626465\r\nRP-KeyType: 0\r\n" +
                   "RP-Key: 000102030405060708090A0B0C0D0E0F\r\nPS5-Nickname: Salon\r\n";
        var r = Ps5Registration.ParseResult("192.168.1.20", Encoding.ASCII.GetBytes(body));
        Assert.Equal("ebaebbde", r.RegistKey);
        Assert.Equal("Salon", r.Nickname);
        Assert.Equal("AAECAwQFBgcICQoLDA0ODw==", r.MorningBase64);
        Assert.Throws<RemotePlayException>(() => Ps5Registration.ParseResult("h", Encoding.ASCII.GetBytes("PS5-Mac: 00\r\n")));
    }

    [Fact]
    public void Remote_play_settings_survive_old_files()
    {
        var path = Path.Combine(Path.GetTempPath(), $"oc-rp-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{\"Version\":2,\"RemotePlay\":null}");
        try
        {
            var s = SettingsStore.Load(path);
            Assert.NotNull(s.RemotePlay);
            Assert.False(s.RemotePlay.IsPaired);
            Assert.True(s.RemotePlay.Embedded);
            Assert.False(s.RemotePlay.Dubbing);
            Assert.False(s.RemotePlay.PcAudio);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Dubbing_keeps_stream_window_visible()
    {
        var rp = new RemotePlaySettings { Embedded = true, Dubbing = true };
        Assert.False(rp.HideStreamWindow);
        rp.Dubbing = false;
        Assert.True(rp.HideStreamWindow);
        // Görüntü yalnız uygulama içinde: eski "pencereyi gizle" ayarı kapalı olsa da pencere yalnız dublajda görünür.
        rp.Embedded = false;
        Assert.True(rp.HideStreamWindow);
    }

    [Fact]
    public void Pc_audio_sets_volume()
    {
        Assert.Equal("0", new RemotePlaySettings().AudioVolume);
        Assert.Equal("100", new RemotePlaySettings { PcAudio = true }.AudioVolume);
    }

    [Theory]
    [InlineData("https://my.account.sony.com/central/signin/?x=1", true)]
    [InlineData("https://auth.api.sonyentertainmentnetwork.com/2.0/oauth/authorize", true)]
    [InlineData("https://remoteplay.dl.playstation.net/remoteplay/redirect", true)]
    [InlineData("http://my.account.sony.com/", false)]
    [InlineData("https://sony.com.example.net/", false)]
    [InlineData("https://evilsony.com/", false)]
    [InlineData("not a url", false)]
    public void Login_window_trusts_only_sony_https_pages(string url, bool expected) =>
        Assert.Equal(expected, PsnAuth.IsSonyPage(url));
}
