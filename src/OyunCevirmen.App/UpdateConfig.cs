namespace OyunCevirmen.App;

/// <summary>
/// Güncellemelerin geleceği GitHub deposu. Depoyu açtıktan sonra yalnız bu satırı değiştirin, ör.
/// "https://github.com/kullaniciadi/OyunCevirmen". Boş bırakılırsa uygulama güncelleme denetlemez.
/// </summary>
public static class UpdateConfig
{
    public const string GitHubRepositoryUrl = "";

    /// <summary>Kullanılan adres: yukarıdaki sabit ya da GitHub iş akışının derlemeye gömdüğü depo adresi.</summary>
    public static string Repository => BuildInfo.Pick(GitHubRepositoryUrl, "UpdateRepository");

    /// <summary>Uygulamanın tanıtım/indirme sayfası (Hakkında sekmesinde gösterilir).</summary>
    public const string HomePage = "";
}
