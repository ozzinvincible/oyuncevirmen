// Bu dosya chiaki-ng'nin lib/src/rpcrypt.c dosyasından C#'a taşınmıştır.
// Copyright (C) chiaki-ng katkıcıları. Lisans: GNU AGPL 3.0 (LicenseRef-AGPL-3.0-only-OpenSSL).
// Kaynak: https://github.com/chiaki-ng/chiaki-ng

using System.Security.Cryptography;

namespace OyunCevirmen.Core.RemotePlay;

/// <summary>
/// Remote Play kayıt (eşleştirme) şifrelemesi, yalnız PS5 için: anahtar (bright) PIN ve sabit tablodan, IV ise
/// HMAC-SHA256(ambassador || sayaç) üzerinden türetilir; veri AES-128-CFB128 ile şifrelenir.
/// </summary>
public sealed class RpCrypt
{
    public const int KeySize = 0x10;

    private static readonly byte[] Ps5Keys0 = Convert.FromBase64String(
        "JNjCaUxneHHuMb0rg7IdYcmnju2a02prXMg1eack4hcGYC7f9NsnEFXZ6hZOkAy/QG9UpTFwLV0eJ983QLqdXf/hBXCA1LfCln8vQutaCN7BtVIV9rXy2Wmlx8R/RmSk/UaYp+Eqjm+vZUIoucJvPuPkTuRbnWAQuFqwfQQMTCR4vbi624/joHVtKMIzWzKD3VGwpY0JZuRcuHAL5oIUttKwwuBV84StnTr4d/Wdmql98UUbm1Ul2MH/A6VICxsZDL3gzUjzLJkZ1ri71jVDb3Hj7z6XuOlAqEfg4AEWnafllEsd0oCif/KYEDgNuFbDektMhewvI4mv1bqarbBhnFG0bQJJJqQ0hCA1MCMKRxQyGpYO6A+WltS6aDpnFXTg1mBMaFBzFC8RWazIMtHbTIqUdTNh0dT9qmphaNiuMU+4B3snD/kLsMJks3Lqi4dACbSCtK12+TYFYInIIOul8VELJ6fwdoSW67EuwoUovEg01AGNWyVU4MRPoPqZjW16ZLGpXaT59SLrmvSoenhLf+KLBFBDfSYtGZg4ak8tMBUuT825zp6NEsn+M4uEzltA439ybWyKap5U8eNkXW5/rBrn9/oAIu0rI/pYxetEkl3MqoKfI/umyWUq4HkSZSw0xSMWycwFMPOWC5BnGqdpTD5DJJ1OaL2LdW6dB28aaro=");

    private static readonly byte[] Ps5Keys1 = Convert.FromBase64String(
        "eU14MP4QUkyokFuafl/T4RPg8Q+j57tFf9yO1fEEXHhR7/hlWQM5hDeuWd8jtmA05kvi9UwTxtr5/bNlhNZF7CwA8u3cy5NuYUbl1gGU7niFDmhetVvN02NB/IFDHG98uui9hjHVcH+1SpA+hOFx4AKZ9HHnAu02r95WwpDgrsL5r1PG2GIWMif7bptIxur/b3gCIpgsH7+wjqk5vN8X3tcO4XoBDsOH/Krkaw9bCvEYGYrlLDabQDCZJJRI10eyr2uMQJ5NbTQHwSYvuxT3vDZSvYT+Spr0its0iarxDZQLkvQc5Gx5LW7AGQrVVZQUBRPCYiOz1CbERFZ6zRzq1HS5NkCfCPtJYgWSmK0dn4p2i9QPIUB2thaRRZNmzBLqTfQJ4qwz0G9DUQc+15UsHh8MJLMOOu+V9et33SDyNZjyrqlm5hPvXTotZu3iHukySkC/N8ZwKdmMoWFKKT3HVZyUnskRRRAopyfR09CEecepsPavRYw81N879w2iTxOXeCfwSMClq4MBBdAS1x4SOk6Yd666sU61O1nKbaURgJGcB2lZWlNwfJWXEW1mjaO9uy2wv5sQy8cPW35n4rBLuhASubyX/UjkisEPoTCdViAkGn1boLS+nThPtFaoTRN8ROiEl+t4LFKF5KL289lxnu64EUf7qRvHQMbhGW1QoSo=");

    private static readonly byte[] HmacKeyPs5 = [0x46, 0x46, 0x87, 0xb3, 0x49, 0xca, 0x8c, 0xe8, 0x59, 0xc5, 0x27, 0x0f, 0x5d, 0x7a, 0x69, 0xd6];

    public byte[] Bright { get; } = new byte[KeySize];
    public byte[] Ambassador { get; } = new byte[KeySize];

    /// <summary>Kayıt için PS5 anahtarını kurar (chiaki_rpcrypt_init_regist).</summary>
    public static RpCrypt ForRegistPs5(byte[] ambassador, int key0Offset, uint pin)
    {
        if (ambassador.Length != KeySize) throw new ArgumentException("ambassador 16 bayt olmalı", nameof(ambassador));
        if (key0Offset is < 0 or >= 0x20) throw new ArgumentOutOfRangeException(nameof(key0Offset));
        var c = new RpCrypt();
        ambassador.CopyTo(c.Ambassador, 0);
        for (int i = 0; i < KeySize; i++) c.Bright[i] = Ps5Keys0[i * 0x20 + key0Offset];
        c.Bright[0xc] ^= (byte)(pin >> 24);
        c.Bright[0xd] ^= (byte)(pin >> 16);
        c.Bright[0xe] ^= (byte)(pin >> 8);
        c.Bright[0xf] ^= (byte)pin;
        return c;
    }

    /// <summary>İstek gövdesine gömülen "aeropause" (chiaki_rpcrypt_aeropause, PS5).</summary>
    public static byte[] AeropausePs5(int key1Offset, byte[] ambassador)
    {
        if (key1Offset is < 0 or >= 0x20) throw new ArgumentOutOfRangeException(nameof(key1Offset));
        var a = new byte[KeySize];
        const int wurzelbert = 0xD3; // (uint8_t)-0x2d
        for (int i = 0; i < KeySize; i++)
            a[i] = (byte)((ambassador[i] ^ Ps5Keys1[i * 0x20 + key1Offset]) + wurzelbert + i);
        return a;
    }

    public byte[] GenerateIv(ulong counter)
    {
        var buf = new byte[KeySize + 8];
        Ambassador.CopyTo(buf, 0);
        for (int i = 0; i < 8; i++) buf[KeySize + i] = (byte)(counter >> (56 - 8 * i));
        return HMACSHA256.HashData(HmacKeyPs5, buf).AsSpan(0, KeySize).ToArray();
    }

    public byte[] Encrypt(ulong counter, ReadOnlySpan<byte> data) => Cfb128(counter, data, encrypt: true);

    public byte[] Decrypt(ulong counter, ReadOnlySpan<byte> data) => Cfb128(counter, data, encrypt: false);

    /// <summary>AES-128-CFB128, dolgusuz ve uzunluk 16'nın katı olmak zorunda değil (OpenSSL EVP_aes_128_cfb128 gibi).</summary>
    private byte[] Cfb128(ulong counter, ReadOnlySpan<byte> data, bool encrypt)
    {
        using var aes = Aes.Create();
        aes.Key = Bright;
        var register = GenerateIv(counter);
        var stream = new byte[KeySize];
        var output = new byte[data.Length];
        for (int off = 0; off < data.Length; off += KeySize)
        {
            aes.EncryptEcb(register, stream, PaddingMode.None);
            int n = Math.Min(KeySize, data.Length - off);
            for (int i = 0; i < n; i++)
            {
                output[off + i] = (byte)(data[off + i] ^ stream[i]);
                register[i] = encrypt ? output[off + i] : data[off + i];
            }
        }
        return output;
    }
}
