using System.Reflection;

namespace OyunCevirmen.App;

/// <summary>Derleme sırasında -p:Ad=Değer ile gömülen ayarları okur (bkz. OyunCevirmen.App.csproj).</summary>
internal static class BuildInfo
{
    public static string Get(string key) =>
        typeof(BuildInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == key)?.Value ?? "";

    /// <summary>Koddaki sabit doluysa o, değilse derlemeye gömülen değer.</summary>
    public static string Pick(string constant, string key) => string.IsNullOrWhiteSpace(constant) ? Get(key).Trim() : constant.Trim();
}
