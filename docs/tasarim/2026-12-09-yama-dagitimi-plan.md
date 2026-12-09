# Hazır yama dağıtımı — uygulama planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Hazır yamalar GitHub'daki `oyuncevirmen-yamalar` deposundan indirilir, kendiliğinden güncellenir; GameTranslator klasörü okunmaz.

**Architecture:** Depoya gönderim → iş akışı `katalog.json` + yamaları `yamalar` sürümüne koyar. Uygulamada Core'da saf
karşılaştırma mantığı (`PackSync`), App'te indiren servis (`PackStore`); AppController zamanlar, Hazır Yamalar sekmesi gösterir.

**Tech Stack:** .NET 10 WPF, xUnit, GitHub Actions (gh CLI, ubuntu-latest), Python yok.

**Spec:** docs/tasarim/2026-12-09-yama-dagitimi.md

## Global Constraints

- GitHub API'si uygulamada kullanılmaz; yalnız `https://github.com/ozzinvincible/oyuncevirmen-yamalar/releases/download/yamalar/<dosya>`.
- İndirilen dosya SHA-256 doğrulanmadan yamanın yerine geçmez; geçici dosya `<ad>.indiriliyor`.
- Oyun sırasında (IsActive || LiveRunning || RemotePlay.Streaming) kendiliğinden indirme yok; düğme yine indirir.
- Kullanıcının kendi eklediği yama silinmez; yalnız kayıtta (`yamalar\depo.json`) bizim indirdiğimiz görünenler silinir.
- Zamanlama: açılıştan 10 sn sonra, sonra 6 saatte bir.

## Review Focus

1. Profilde eski GameTranslator yolu kayıtlı (`...\GameTranslator\packs\gta-6.json.gz`) → aynı dosya adlı yama bizim klasörde varsa ona bağlanmalı (Task 3, test `ResolvesMovedPackPath`).
2. İnternet yok / katalog 404 → sessizce geçilir, yüklü yamalar kalır, olaylara tek satır yazılır (Task 2, `FailedCatalogKeepsPacks` elle doğrulama).
3. Yüklü (o an kullanılan) yama güncellenince dosya kilitli olabilir → PackLibrary dosyayı tutmuyor (bellekte), taşıma `File.Move(overwrite:true)`; sonra LoadPack yeniden çağrılır.
4. Katalogdaki kimlik dosya adına uymayan karakter içeriyor (`../x`) → reddedilir (Task 1, `RejectsUnsafeIds`).
5. Yayıncının bilgisayarında aynı yama hem GameTranslator hem bizim klasörde → artık yalnız bizim klasör okunur, çift kayıt olmaz.

---

### Task 1: PackSync (Core, saf mantık)

**Files:** Create `src/OyunCevirmen.Core/Translation/PackSync.cs`; Test `tests/OyunCevirmen.Tests/PackSyncTests.cs`

**Interfaces — Produces:**
- `record RemotePack(string Id, string Title, long Size, string Sha256, bool Pool)`; `FileName => Id + ".json.gz"`.
- `static IReadOnlyList<RemotePack> PackSync.ParseCatalog(string json)` — `{"bicim":1,"yamalar":[{"id","baslik","boyut","sha256","havuz"}]}`; güvensiz kimlik (`^[a-z0-9][a-z0-9-]{0,80}$` dışı) atlanır; bilinmeyen `bicim` > 1 → boş liste.
- `record SyncPlan(IReadOnlyList<RemotePack> Download, IReadOnlyList<string> Delete)`.
- `static SyncPlan PackSync.Plan(IReadOnlyList<RemotePack> remote, IReadOnlyDictionary<string,string> localSha /*id→sha*/, IReadOnlySet<string> ownedIds /*bizim indirdiklerimiz*/)` — sha farklı ya da yerelde yok → Download; ownedIds içinde olup katalogda olmayan → Delete; ownedIds dışındaki yerel dosyaya dokunulmaz.
- `static string PackSync.Sha256Of(Stream)` küçük harf hex.

- [ ] Test: `ParsesCatalog`, `RejectsUnsafeIds` (`"../x"`, `"A B"` atlanır), `PlansNewAndChanged`, `DeletesOnlyOwnedMissing`, `KeepsUserOwnPack`.
- [ ] Çalıştır, kırmızı gör; yaz; yeşil; commit.

### Task 2: PackStore servisi (App)

**Files:** Create `src/OyunCevirmen.App/Services/PackStore.cs`

**Interfaces:**
- Consumes: Task 1.
- Produces: `class PackStore(string folder)` ile
  - `const string BaseUrl = "https://github.com/ozzinvincible/oyuncevirmen-yamalar/releases/download/yamalar/"`
  - `Task<PackSyncResult> SyncAsync(IProgress<(string Title,int Percent)>? progress, CancellationToken ct)`; `record PackSyncResult(bool Ok, IReadOnlyList<string> Added, IReadOnlyList<string> Updated, IReadOnlyList<string> Removed, string Message)`
  - `IReadOnlyDictionary<string,RemotePack> Remote` (son katalog), `DateTime? LastCheck`.
- Kayıt `folder\depo.json`: `{ "<id>": {"sha256","boyut","degisme"} }` — yerel sha her seferinde yeniden hesaplanmaz; dosya boyutu/değişme zamanı kayıtla aynıysa kayıttaki sha kullanılır.
- HttpClient (UserAgent "OyunCevirmen", 15 sn katalog, 10 dk yama), indirme `.indiriliyor`'a, sha doğrula, `File.Move(overwrite:true)`.
- Hata (ağ/404/bozuk) → `Ok=false`, Message Türkçe; yüklü yamalar kalır.

- [ ] Elle doğrulama: `--packsynctest <klasör>` UiShots modu, sahte katalog yerine gerçek depo (Task 5'ten sonra) → indirilen dosya listesi ve sha'lar yazılır.

### Task 3: AppController bağlantısı

**Files:** Modify `src/OyunCevirmen.App/Services/AppController.cs`; Test `tests/OyunCevirmen.Tests/PackSyncTests.cs`

- `PackFolders` yalnız `(OwnPackFolder, "Oyun Çevirmen")`.
- `PackStore Store`; `Task<PackSyncResult> SyncPacksAsync(bool manual)`: meşgulken ve `!manual` ise dönmez; bitince `RefreshPacks()`, dizin yeniden kurulur (`BuildPackIndex()` her değişiklikte), yüklü yama güncellendiyse `LoadPack()`, olaylara "Hazır yamalar güncellendi: …"; `PackSyncChanged` olayı.
- Zamanlayıcı: `PackSyncLoopAsync` — 10 sn, sonra 6 saat; meşgulse 2 dakikada bir yeniden dener.
- Taşınmış yol: `static string? PackCatalog.ResolvePath(string savedPath, IReadOnlyList<PackEntry> packs)` (Core) — dosya yoksa aynı dosya adlı yamayı döndürür; `LoadPack` ve profil gösterimi bunu kullanır, bulunca profili yeni yola kaydeder.
- [ ] Test `ResolvesMovedPackPath`; kırmızı → yeşil; commit.

### Task 4: Hazır Yamalar sekmesi

**Files:** Modify `MainWindow.xaml` (1114-1160), `MainWindow.xaml.cs`

- Sol listenin üstüne: **"Yamaları Tara ve Güncelle"** ana düğme (`SyncPacks_Click`) + durum satırı `PackSyncText` ("Son denetim: 5 dk önce · 9 yama" / "İndiriliyor: GTA 6 %42" / hata).
- Liste satırında boyutun yanında durum: "Güncel" / "Güncelleme var" (Remote sha ≠ yerel). PackEntry'ye dokunmadan, `PackRow` görünüm kaydıyla.
- "Yenile" düğmesi kaldırılır (yerini yeni düğme alır); "Yama ekle…", "Klasörü aç" kalır.
- PackEmpty metni: "Hazır yamalar indiriliyor… İnternet yoksa 'Yamaları Tara ve Güncelle'ye basın."
- [ ] Derle, `--packsynctest` ekran görüntüsü; commit.

### Task 5: Depo ve iş akışı (yayıncı onaylı, Chrome ile)

**Files:** yeni depo `ozzinvincible/oyuncevirmen-yamalar`: `yamalar/*.json.gz` (12 dosya), `.github/workflows/yayinla.yml`, `BENIOKU.md`; bu depoda `docs/YAYINCI.md`'ye "Yama yayınlama" bölümü.

- İş akışı (push `yamalar/**` ve workflow_dispatch): her dosyadan `id`=dosya adı, `baslik`=içteki `title` (gzip+jq), boyut, sha256 → `katalog.json`; `gh release view yamalar || gh release create yamalar`; `gh release upload yamalar yamalar/*.json.gz katalog.json --clobber`; sürümde olup klasörde olmayan `.json.gz` → `gh release delete-asset`.
- Yükleme: yerel klon (`git clone`), dosyaları kopyala, `git push` (kimlik bilgisi bu bilgisayarda kayıtlı).
- [ ] Doğrula: `curl -L .../releases/download/yamalar/katalog.json` 12 yama; Task 2 elle doğrulaması.

### Task 6: Bitiş

- [ ] Tüm testler, derleme 0 hata; README/rehberde "GameTranslator kurulu olmalı" ifadesi kalmamalı; commit; sürüm numarasını kullanıcıya sor.
