namespace OyunCevirmen.Core.Update;

/// <summary>
/// Zorunlu güncelleme kuralı: kullanılan sürüm en yeni sürümün en az <see cref="ForceAfterReleases"/> sürüm
/// gerisindeyse uygulama kullanılmadan önce güncellenmelidir. Her yayın yama numarasını bir artırdığı için
/// (1.0.22 → 1.0.23 …) aradaki fark yama numaralarından sayılır.
/// </summary>
public static class UpdatePolicy
{
    public const int ForceAfterReleases = 3;

    /// <summary>"v1.0.25" en yeni sürümüne göre "1.0.22" kaç sürüm geride? Okunamazsa ya da güncelse 0.</summary>
    public static int ReleasesBehind(string latestTag, string current)
    {
        if (!TryParse(latestTag, out var latest) || !TryParse(current, out var now) || latest <= now) return 0;
        if (latest.Major == now.Major && latest.Minor == now.Minor) return Math.Max(0, latest.Build) - Math.Max(0, now.Build);
        // Ana ya da ara sürüm değiştiyse: yeni serideki sürüm sayısı (x.y.0 dahil) ve eski seriden en az bir sürüm.
        return Math.Max(0, latest.Build) + 2;
    }

    public static bool MustUpdate(string latestTag, string current) => ReleasesBehind(latestTag, current) >= ForceAfterReleases;

    private static bool TryParse(string text, out Version version) =>
        Version.TryParse((text ?? "").Trim().TrimStart('v', 'V').Split('-', '+')[0], out version!);
}
