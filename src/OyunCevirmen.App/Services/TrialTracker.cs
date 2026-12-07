using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using OyunCevirmen.Core.Settings;

namespace OyunCevirmen.App.Services;

/// <summary>
/// Kayıt olmadan kullanım süresi. Yalnızca çeviri gerçekten çalışırken (canlı mod açık ya da ekranda çeviri varken)
/// sayılır. Değer şifreli olarak iki yerde (uygulama verisi + kayıt defteri) tutulur ve büyük olanı geçerlidir;
/// uygulamayı silip kurmak süreyi sıfırlamaz. Not: istemci tarafında tutulan bir sayaç tamamen kurcalanamaz değildir;
/// amaç dürüst kullanıcıyı kayda yönlendirmektir.
/// </summary>
public sealed class TrialTracker
{
    private const string RegistryPath = @"Software\OyunCevirmen";
    private const string RegistryValue = "d";
    private static readonly string FilePath = Path.Combine(SettingsStore.DataDirectory, "deneme.dat");
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("OyunCevirmen.deneme.v1");

    private readonly object _lock = new();
    private double _usedSeconds;
    private double _unsaved;

    public TrialTracker(int limitMinutes)
    {
        LimitSeconds = limitMinutes * 60;
        _usedSeconds = Math.Max(ReadFile(), ReadRegistry());
    }

    public double LimitSeconds { get; }
    public double UsedSeconds { get { lock (_lock) return _usedSeconds; } }
    public bool Expired => UsedSeconds >= LimitSeconds;
    public TimeSpan Remaining => TimeSpan.FromSeconds(Math.Max(0, LimitSeconds - UsedSeconds));

    public string RemainingText
    {
        get
        {
            var r = Remaining;
            if (r <= TimeSpan.Zero) return "deneme süresi doldu";
            return r.TotalMinutes >= 1 ? $"{Math.Ceiling(r.TotalMinutes):0} dakika deneme kaldı" : $"{r.Seconds} saniye deneme kaldı";
        }
    }

    /// <summary>Kullanım süresine ekler; 15 saniyede bir diske yazar.</summary>
    public void Add(double seconds)
    {
        if (seconds <= 0) return;
        lock (_lock)
        {
            _usedSeconds += seconds;
            _unsaved += seconds;
            if (_unsaved < 15 && _usedSeconds < LimitSeconds) return;
            _unsaved = 0;
        }
        Save();
    }

    public void Save()
    {
        double value;
        lock (_lock) value = _usedSeconds;
        var blob = Protect(value);
        try
        {
            Directory.CreateDirectory(SettingsStore.DataDirectory);
            File.WriteAllBytes(FilePath, blob);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RegistryPath);
            key.SetValue(RegistryValue, blob, RegistryValueKind.Binary);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    private static byte[] Protect(double seconds)
    {
        var plain = Encoding.UTF8.GetBytes("v1|" + seconds.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        return ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
    }

    private static double Unprotect(byte[]? blob)
    {
        if (blob is null || blob.Length == 0) return 0;
        try
        {
            var text = Encoding.UTF8.GetString(ProtectedData.Unprotect(blob, Entropy, DataProtectionScope.CurrentUser));
            if (text.StartsWith("v1|") && double.TryParse(text[3..], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var v) && v >= 0)
                return v;
        }
        catch (CryptographicException) { }
        return 0;
    }

    private static double ReadFile()
    {
        try { return File.Exists(FilePath) ? Unprotect(File.ReadAllBytes(FilePath)) : 0; }
        catch (IOException) { return 0; }
    }

    private static double ReadRegistry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RegistryPath);
            return Unprotect(key?.GetValue(RegistryValue) as byte[]);
        }
        catch (Exception) { return 0; }
    }
}
