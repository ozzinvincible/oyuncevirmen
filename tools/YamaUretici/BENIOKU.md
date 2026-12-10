# Yama Üretici

Oyun Çevirmen'in hazır Türkçe yamalarını (`<oyun>.json.gz`) her oyunda **aynı yöntemle** üreten komut satırı aracı:
oyuna özel sözlük, bağlamlı çeviri ve ikinci bir denetim geçişi.

Araç `OyunCevirmen.Core`'u kullanır: yama anahtarı uygulamanın kendi `PackLibrary.HashKey` işlevidir
(`TextMatch.Normalize` ile sadeleştirilmiş İngilizcenin SHA-256'sının ilk 16 onaltılık hanesi). Üretilen dosya,
uygulamanın yüklediği biçimin aynısıdır; testler dosyayı uygulamanın `PackLibrary.Load` / `PackCatalog.ReadHeader`
kodlarıyla açar.

## Kurulum

```
dotnet build tools/YamaUretici
```

.NET SDK PATH'te değilse: `%LOCALAPPDATA%\Microsoft\dotnet-sdk\dotnet.exe`. Çalıştırma:
`dotnet run --project tools/YamaUretici -- <komut> ...` ya da `tools/YamaUretici/bin/Debug/net10.0/YamaUretici.exe`.

Anahtarlar yalnız ortam değişkeninden okunur, hiçbir yere yazılmaz ve ekrana basılmaz:

- Gemini: `GEMINI_API_KEY`
- Claude: `ANTHROPIC_API_KEY` (ya da bir kez `ant auth login`; araç o oturumu da kullanır)

## İş akışı

```
topla → cevir → denetle → (ornek ile göz at) → paketle
```

Her oyunun bir **çalışma klasörü** vardır (varsayılan `calisma/<oyun>`, ya da `--calisma`):

| Dosya | Ne |
|---|---|
| `satirlar.jsonl` | `topla` çıktısı: tekil satırlar (`k` anahtar, `sira`, `id`, `sahne`, `konusan`, `en`) |
| `ceviriler.jsonl` | `cevir` çıktısı (yalnız sona eklenir) |
| `denetim.jsonl` | `denetle` çıktısı (yalnız sona eklenir) |
| `ilerleme.json` | son aşamanın durumu: yapılan/kalan satır, istek ve jeton sayıları |
| `denetim-raporu.md` | denetim raporu |
| `paket/<oyun>.json.gz` | `paketle` çıktısı |

Bütün aşamalar **kaldığı yerden sürer**: Ctrl+C ya da çökme olursa biten parçalar kayıtlıdır; aynı komutu yeniden
çalıştırmak yalnız eksikleri yapar. Başarısız bir parça atlanır ve sonraki çalıştırmada yeniden denenir.

### 1. topla

```
YamaUretici topla --calisma calisma/rdr2 dokum1.csv dokum2.jsonl
```

Girdi CSV (başlık satırı zorunlu; `,` `;` ya da sekme ayırıcı, tırnaklı alanlar desteklenir) ya da JSONL:

```
id,scene,speaker,en
1,Kamp - Sabah,Dutch,"We need money, boys. And we need it fast!"
```

```
{"id": 1, "scene": "Kamp - Sabah", "speaker": "Dutch", "en": "We need money, boys."}
```

Aynı anahtarı veren satırlar (büyük/küçük harf, noktalama ve boşluk farkı) bir kez tutulur; ilk geçtiği yerin sahnesi ve
konuşanı kalır. Satır sırası döküm sırasıdır; bağlam bu sıraya göre kurulur, bu yüzden dökümü oyundaki akış sırasıyla
verin.

### 2. cevir

```
YamaUretici cevir --oyun red-dead-redemption-2 --motor claude
YamaUretici cevir --oyun red-dead-redemption-2 --motor gemini --model gemini-flash-latest
```

- Satırlar 40'lık parçalarla gider (`--parca`). Her istekte: parçanın satırları (sahne + konuşan + İngilizce) ve
  parçadan önceki **4 satır** (konuşan + İngilizce + yapılmış Türkçe) bağlam olarak.
- Sistem istemi: genel kurallar + oyunun sözlüğü (terimler, korunacak adlar, kurallar). Oyun boyunca değişmez; Claude'da
  önbelleğe alınır (ilk istekten sonra indirimli okunur).
- Yanıt katı JSON'dur (`{"ceviriler":[{"i":0,"tr":"..."}]}`); eksik ya da boş satırlar kaydedilmez, sonra yeniden istenir.
- Parçalar sırayla gider (bir parçanın bağlamı öncekinin çevirisidir).
- Deneme için: `--en-fazla 200` (yalnız 200 satır), `--sahte` (ücretsiz; çeviri = `"[TR] " + İngilizce`).
- Claude efor düzeyi `--efor` (varsayılan `low`; zor diyaloglarda `medium`).

### 3. denetle

```
YamaUretici denetle --oyun red-dead-redemption-2 --motor claude
YamaUretici denetle --oyun red-dead-redemption-2 --yalniz-kural    # yapay zekâsız, ücretsiz
```

Her satır önce **kural denetiminden** geçer (yapay zekâ gerekmez):

| Tür | Kural |
|---|---|
| sözlük | İngilizcede geçen her sözlük terimi Türkçede sözlükteki biçimiyle geçmeli (ek alabilir: `ödül` → `ödülü`) |
| korunacak-ad | `keep` listesindeki ad İngilizcede geçiyorsa Türkçede harfi harfine geçmeli (`Arthur'a` olur) |
| sayı | İngilizcedeki her sayı Türkçede de olmalı (`1,000` = `1.000`) |
| noktalama | `?`, `!`, `…`/`...` kaybolmamalı |
| yer-tutucu | `{0}`, `%s`, `<b>`, `\n` aynen kalmalı |
| küfür (uyarı) | İngilizcede sert küfür varken Türkçede hiç küfür yoksa uyarı (satırı işaretlemez) |

Sonra parçalar (40 satır) yapay zekâ editörüne gider: anlam, sözlük, küfrün yumuşatılması, ton/hitap, noktalama, sayılar.
Editör her satır için `tamam`, `duzelt` (düzeltilmiş satırla) ya da `isaretle` der. Sonuç:

- **tamam** — kural sorunu yoksa (uyarı olabilir).
- **duzeltildi** — editör düzeltti ve düzeltme kural denetiminden geçti; yamaya düzeltilmiş hali girer.
- **isaretli** — editör işaretledi, ya da kural sorunu var, ya da düzeltme kuralları bozuyor. İnsan bakmalı.

`denetim-raporu.md`: sayılar, sorun türleri ve her gruptan 20 örnek. Daha önce denetlenmiş satırları baştan almak için
`--yeniden`. Bir satır sonradan yeniden çevrilirse (ör. `ceviriler.jsonl`'a elle düzeltme eklenirse) kendiliğinden yeniden
denetlenir.

### 4. ornek

```
YamaUretici ornek --oyun red-dead-redemption-2 [--adet 200] [--tohum 7]
```

Rastgele 200 satırı `[durum] Konuşan: EN | TR` olarak yazdırır. Yayından önce en az bir örneği baştan sona okuyun.

### 5. paketle

```
YamaUretici paketle --oyun red-dead-redemption-2 --cikti ../oyuncevirmen-yamalar/yamalar --kaynak "Claude Haiku 5.5, 2026-12-10"
```

Uygulamanın hazır yama biçimi (gzip'li JSON, `format: 2`):

```
{"format":2,"id":"<oyun>","title":"<başlık>","source":"<kaynak>",
 "entries":{"<16 hane anahtar>":"Türkçe satır", ...},
 "segments":{"<anahtar>":"Türkçe cümle", ...},
 "fuzzy":{"version":1,"count":...,"mask":"...","lengths":"...","blooms":"..."}}
```

- `entries`: her satır (denetimde düzeltildiyse düzeltilmiş hali).
- `segments`: çok cümleli satırların cümleleri; yalnız Türkçede cümle sayısı tutuyorsa ve aynı cümle başka yerde farklı
  çevrilmemişse. Ekranda satırın yalnız bir cümlesi okunduğunda da bulunur.
- `fuzzy`: uygulamanın `PackNearIndex.Build` ile kurduğu yakın eşleşme dizini (bozuk okunan uzun satırlar için).
- İşaretli satırları dışarıda bırakmak için `--isaretlileri-alma`.
- Başlık sözlükteki `title`'dan (ya da `--baslik`). Oyun kimliği yalnız küçük harf, rakam ve tire; `pool-` önekli kimlik
  "ek satırlar" havuzu olur. Dosyayı yama deposunun `yamalar/` klasörüne koyunca katalog kendiliğinden güncellenir.

## Sözlük (`sozluk/<oyun>.json`)

Araç önce `./sozluk/<oyun>.json`'a, sonra aracın yanındaki `sozluk/` klasörüne bakar; `--sozluk` ile başka dosya verilebilir.
Sözlük yoksa uyarı verilir ve yalnız genel kurallarla çevrilir. Örnek: [`sozluk/ornek.json`](sozluk/ornek.json)

```json
{
  "title": "Örnek Oyun",
  "terms": {
    "bounty": "ödül",
    "Dead Eye": "Ölüm Gözü",
    "Pinkerton agents": "Pinkerton ajanları"
  },
  "keep": ["Arthur", "Dutch", "Valentine", "Saint Denis"],
  "rules": [
    "Çete üyeleri birbirine 'sen' der.",
    "Küfür eşlemesi: 'fuck' → 'siktir'; 'son of a bitch' → 'orospu çocuğu'.",
    "Ton: 1899 Vahşi Batı; günümüz internet dili yok."
  ]
}
```

| Alan | Anlam |
|---|---|
| `title` | Oyunun adı; istemde ve yama başlığında kullanılır |
| `terms` | `İngilizce → Türkçe` zorunlu karşılıklar. İngilizce eşleşmesi büyük/küçük harf duyarsız ve tam kelimedir; uzun terim kısa olanı kapsar (`Saint Denis Docks` eşleşince `Docks` ayrıca aranmaz) |
| `keep` | Çevrilmeyecek adlar (büyük/küçük harf duyarlı) |
| `rules` | Serbest metin kurallar: hitap (sen/siz), küfür eşlemesi, ton, dönem dili… İsteme aynen eklenir; genel kurallarla çelişirse bunlar geçerlidir |

Sözlüğü çeviriye başlamadan hazırlayın: sonradan eklenen terim önceki çevirileri değiştirmez (`denetle` yine de yakalar ve
düzeltir). Genel kurallar `Istem.cs` içindeki `GenelKurallar` listesindedir.

## Maliyet ve sınırlar

Kaba hesap, 40 satırlık parça başına: girdi ~2–3 bin jeton (satırlar + bağlam) + sistem istemi (sözlüğe göre 1–5 bin, Claude'da
önbellekten), çıktı ~1,5–2 bin jeton. 40.000 satırlık bir oyun ≈ 1.000 istek.

- **Claude Haiku 5.5** (`claude-haiku-5-5`, varsayılan): 1M jeton başına girdi $0,10, çıktı $0,50 (100 bin jetonu aşmayan
  istemlerde). Yukarıdaki oyun için çeviri geçişi kabaca **1–3 $**, denetim geçişi benzer. Önbellek en az 512 jetonluk sistem
  istemlerinde çalışır; `ilerleme.json`'daki `onbellek_okunan_jeton` sıfır kalıyorsa istem çok kısadır.
  Daha zor oyunlarda denetim için `--model claude-sonnet-5-5` (girdi $2, çıktı $10 / 1M) düşünülebilir.
- **Gemini** (`gemini-flash-latest`, varsayılan): ücretsiz katmanda dakika ve gün başına istek sınırı vardır; 429/5xx
  gelince araç bekleyip yeniden dener (10 sn → 2 dk). Günlük sınır dolunca araç durur; ertesi gün aynı komut kaldığı
  yerden sürer. Güncel fiyat ve sınırlar için Google AI Studio'ya bakın.
- Gerçek harcama her çalıştırmada `ilerleme.json`'a yazılır (`girdi_jeton`, `cikti_jeton`, önbellek). Büyük bir oyuna
  başlamadan `--en-fazla 200` ile deneyip jetonları ölçün ve `ornek` ile kaliteyi kontrol edin.
- Fiyatlar 2026-12 itibarıyladır; değişebilir.

## Testler

`tests/YamaUretici.Tests`: kural denetimi, anahtarın uygulamanınkiyle aynılığı ve sahte motorla uçtan uca akış
(10 tekil satır → yama → uygulamanın `PackLibrary` yükleyicisiyle birebir, konuşan önekli, cümle parçası ve bozuk okuma
eşleşmeleri). Ücretli API çağırmaz.

```
dotnet test tests/YamaUretici.Tests
```
