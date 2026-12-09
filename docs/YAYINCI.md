# Yayıncı rehberi — uygulamayı yayınlamak, güncellemek ve hesap sistemini açmak

Bu belge uygulamayı **dağıtan kişi** içindir (kullanıcı rehberi: [`rehber.html`](rehber.html)).
Üç bölüm var: GitHub'da yayınlama ve güncelleme, hesap sistemi (Supabase + Google ile giriş), isteğe bağlı işler.

---

## 1. GitHub'da yayınlama

### 1.1 Depoyu açın (bir kez)

1. github.com'da **New repository** → ad: `OyunCevirmen` → **Public** (herkese açık).
   Otomatik güncelleme, kullanıcıların bilgisayarından GitHub "Releases" sayfasını okur; özel (private) depoda bu
   çalışmaz.
2. Bu klasörde:

   ```powershell
   git remote add origin https://github.com/KULLANICI_ADINIZ/OyunCevirmen.git
   git push -u origin main
   ```

Güncelleme adresini koda yazmanıza gerek yok. GitHub iş akışı paketlerken deponun adresini uygulamaya kendisi gömer.

### 1.2 İlk sürümü yayınlayın

```powershell
git tag v1.0.0
git push origin v1.0.0
```

GitHub'da **Actions** sekmesinde "Sürüm yayınla" iş akışı çalışır (~5 dakika). İş akışı:

1. Testleri çalıştırır.
2. Uygulamayı paketler.
3. **Releases** sayfasına şu dosyaları yükler:
   - `OyunCevirmen-win-Setup.exe`: kullanıcıların indireceği dosya.
   - `OyunCevirmen-win-Portable.zip`: kurulumsuz sürüm.
   - Güncelleme dosyaları.

Kullanıcılara verilecek kalıcı indirme bağlantısı her zaman son sürümü indirir:

```
https://github.com/KULLANICI_ADINIZ/OyunCevirmen/releases/latest/download/OyunCevirmen-win-Setup.exe
```

### 1.3 Güncelleme gönderme

Kodu değiştirin, commit'leyin, itin ve yeni bir sürüm etiketi verin:

```powershell
git push
git tag v1.0.1
git push origin v1.0.1
```

Kurulu uygulamalar açılışta yeni sürümü görür, arka planda indirir ve kapanışta kurar. Kullanıcı hiçbir şey yapmaz.
Sürüm numarası etiketten alınır (`v1.0.1` → `1.0.1`); her yayında bir öncekinden büyük olmalı.

Bilgisayarınızda elle paket denemek için:

```powershell
.\installer\Paketle.ps1 -Version 1.0.0
```

Çıktı `dist\` klasörüne yazılır.

---

## 2. Hesap sistemi: Supabase + Google ile giriş

### Bu ne, neden gerekli?

- **Google ile giriş (OAuth):** Kullanıcı Google'ın kendi sayfasında hesabını seçer. Google uygulamaya "bu kişi x@gmail.com"
  der. Bu yalnızca *kimlik doğrulamadır*. Kullanıcı listesi tutmaz, e-posta + şifre ile kayıt sunmaz.
- **Supabase:** Ücretsiz bir hesap sunucusu (ücretsiz planda ayda 50.000 aktif kullanıcıya kadar). Kendi sunucunuzu
  kurmadan iki şeyi birden sağlar:
  - **E-posta + şifre** ile kayıt/giriş.
  - **Google ile giriş** (arkada Google OAuth'u kullanır).

  Kayıtlı kullanıcıları panelinde listeler.

Kısacası "Google ile giriş" düğmesi yine Google'dır. Supabase onu ve e-posta kaydını tek yerde toplayan, kullanıcı
listesini tutan arka uçtur. Uygulama Supabase'in herkese açık giriş uç noktalarıyla konuşur; ayrıca sunucu kodu yoktur.

> **Bu ayarlar yapılmadan** uygulama girişsiz ve süresiz çalışır, deneme sayacı kapalıdır. Önce uygulamayı bu hâliyle
> yayınlayıp hesap sistemini sonra açabilirsiniz.

### 2.1 Supabase projesi (5 dakika)

1. [supabase.com](https://supabase.com) → **Start your project** → GitHub hesabınızla ya da e-postayla kayıt olun.
2. **New project**:
   - Ad: `OyunCevirmen`.
   - Database password: güçlü bir şifre seçip bir yere saklayın.
   - Region: **Central EU (Frankfurt)**. Türkiye'ye en yakın bölge budur.
   - Plan: **Free**.
3. Proje açılınca **Project Settings → API Keys** sayfasından şu ikisini not edin:
   - **Project URL**, örn. `https://abcdefghijkl.supabase.co`. Proje ana sayfasındaki **Connect** düğmesinde de görünür.
   - **anon public** anahtar (`eyJ...` ile başlar) ya da yeni adıyla **publishable** anahtar (`sb_publishable_...`).

   Bu anahtar herkese açık olacak şekilde tasarlanmıştır; uygulamaya gömmek güvenlidir.
   **`service_role` / `secret` anahtarı ASLA kullanmayın, kimseyle paylaşmayın.**

### 2.2 Giriş ayarları

1. **Authentication → URL Configuration**:
   - **Site URL:** Uygulamanın GitHub sayfası, örn. `https://github.com/KULLANICI_ADINIZ/OyunCevirmen`.
     Kullanıcı e-postadaki doğrulama bağlantısına tıklayınca bu sayfa açılır.
   - **Redirect URLs → Add URL:** `http://127.0.0.1:53682/**`

   Google ile girişte tarayıcı, işi bitince kullanıcının kendi bilgisayarındaki bu adrese döner; uygulama orada bekler.
   Bu adres listede yoksa Supabase kullanıcıyı Site URL'ye gönderir ve uygulama "kod gelmedi" hatası verir.
2. **Authentication → Sign In / Providers → Email**: açık olmalı (varsayılan).
   - **Confirm email** açıksa kayıt olan herkese doğrulama e-postası gider. Supabase'in yerleşik e-posta servisi
     **saatte yalnızca birkaç e-posta** gönderir; deneme için yeter, gerçek dağıtım için yetmez. İki seçenek:
     - **Confirm email**'i kapatın: kayıt olan hemen giriş yapar.
     - **Authentication → Emails → SMTP Settings** bölümünden kendi e-posta servisinizi bağlayın (Resend, Brevo gibi
       servislerin ücretsiz planları yeterli).
   - **Authentication → Emails → Templates** bölümünde doğrulama ve şifre sıfırlama e-postalarını Türkçeleştirebilirsiniz.

### 2.3 Google ile giriş (10 dakika)

1. [console.cloud.google.com](https://console.cloud.google.com) → üstte proje seçici → **New project** → ad: `OyunCevirmen`.
2. Sol menü **APIs & Services → OAuth consent screen**. Yeni arayüzde bu sayfa **Google Auth Platform** adıyla açılır.
   - App name: `Oyun Çevirmen`, User support email: e-postanız.
   - Audience: **External**.
   - Kaydedin.
   - **Audience** sayfasında yayın durumunu **In production** yapın. Aksi hâlde yalnızca "test kullanıcısı" olarak
     eklediğiniz kişiler giriş yapabilir.
   - İstenen izinler yalnızca `email`, `profile`, `openid`; Google bunlar için inceleme istemez.
3. **Clients** (ya da **Credentials → Create credentials → OAuth client ID**):
   - Application type: **Web application**.
   - **Authorized redirect URIs:** Supabase'deki Google sayfasında yazan **Callback URL**,
     yani `https://abcdefghijkl.supabase.co/auth/v1/callback`.
   - **Create**'e basın, çıkan **Client ID** ve **Client secret**'ı kopyalayın.
4. Supabase'e dönün: **Authentication → Sign In / Providers → Google**:
   - **Enable**'ı açın.
   - Client ID ve Client Secret'ı yapıştırın.
   - **Save**'e basın.

### 2.4 Değerleri uygulamaya verin

**Önerilen yol: koda dokunmadan.** GitHub deponuzda:

1. **Settings → Secrets and variables → Actions → Variables** → **New repository variable**.
2. İki değişken ekleyin:
   - `SUPABASE_URL` = Project URL
   - `SUPABASE_ANON_KEY` = anon / publishable anahtar

Bir sonraki sürüm etiketinde (ör. `v1.0.1`) iş akışı bunları uygulamaya gömer ve hesap sistemi açılır.

**Diğer yol:** `src/OyunCevirmen.App/AuthConfig.cs` dosyasındaki `SupabaseUrl` ve `SupabaseAnonKey` sabitlerini doldurun.

**Bilgisayarınızda denemek için:**

```powershell
.\installer\Paketle.ps1 -Version 1.0.0 -SupabaseUrl https://abcdefghijkl.supabase.co -SupabaseAnonKey eyJ...
```

Ardından `dist\OyunCevirmen-win-Portable.zip` içindeki uygulamayı açın. Ana sayfada "Deneme sürümü: 30 dakika deneme
kaldı" kartı görünmeli; **Giriş yap / Kayıt ol** ile Google ve e-posta girişini deneyin.

### 2.5 Kullanıcılar

Supabase → **Authentication → Users**: kayıt olan herkes, giriş yöntemi ve son giriş zamanı. Bir kullanıcıyı buradan
silebilir ya da engelleyebilirsiniz.

### 2.6 Deneme süresi nasıl çalışır?

- **Süre:** `AuthConfig.TrialMinutes`, varsayılan 30.
- **Ne sayılır:** Yalnızca çeviri gerçekten çalışırken. Canlı mod açıkken ya da ekranda çeviri varken.
- **Nerede saklanır:** Şifreli olarak iki yerde: `%APPDATA%\OyunCevirmen\deneme.dat` ve kayıt defterinde
  `HKCU\Software\OyunCevirmen`. Uygulamayı silip yeniden kurmak süreyi sıfırlamaz.
- **Sınırı:** Bilgisayarda tutulan bir sayaç, bilgili bir kullanıcı tarafından sıfırlanabilir; tam koruma sunucu
  tarafında kullanım takibi ister. Amaç dürüst kullanıcıyı ücretsiz kayda yönlendirmektir.
- **Süre bitince:** Çeviri durur, giriş penceresi açılır. Giriş yapan kullanıcı sınırsız kullanır; oturum bilgisayarda
  şifreli tutulur ve kendiliğinden yenilenir.

---

## 3. İsteğe bağlı

### Çevrimiçi kişi sayacı (Cloudflare)

Ana ekrandaki "Şu an X kişi Oyun Çevirmen ile oynuyor · son 24 saatte Y kişi" satırı küçük bir Cloudflare Worker'dan
gelir. Kurulum adımları: [`sunucu/sayac/BENIOKU.md`](../sunucu/sayac/BENIOKU.md). Yayınladıktan sonra çıkan adresi
GitHub'da **Settings → Secrets and variables → Actions → Variables** altına `COUNTER_URL` olarak ekleyin (ya da
yerel paketlemede `.\installer\Paketle.ps1 -CounterUrl https://...`). Adres yoksa satır görünmez.

### Kod imzalama (SmartScreen uyarısını kaldırmak)

İmzasız kurulum dosyasında Windows "bilgisayarınızı korudu" uyarısı gösterir; kullanıcı **Ek bilgi → Yine de çalıştır**
ile geçer (rehberde anlatıldı). Uyarıyı kaldırmak için bir kod imzalama hizmeti gerekir. Örneğin Microsoft
**Azure Trusted Signing** aylık düşük bir ücretle sunulur.

İmza, Velopack'e parametre olarak verilir:

- `vpk pack ... --azureTrustedSignFile metadata.json`, ya da
- sertifika ile `--signParams`.

### Lisans

Oyun Çevirmen AGPL-3.0 ile dağıtılır (depo kökünde `LICENSE`). Sebep: PS5 eşleştirme kodu AGPL lisanslı chiaki-ng'den
taşındı. Sonuç: uygulamayı dağıttığınız herkes kaynak koduna erişebilmeli. GitHub deposunun herkese açık olması ve
sürüm notlarında depo bağlantısının bulunması bunu karşılar. Değiştirilmiş sürüm dağıtırsanız değişiklikleri de yayımlayın.

Uygulama GameTranslator'dan kod içermez. Hazır yamalar aynı açık biçimi (normalleştirilmiş metnin SHA-256 özeti)
kullanır.

Kullanılan bileşenlerin lisansları Hakkında sekmesinde listelenir:

- ONNX Runtime: MIT
- PaddleOCR modelleri: Apache-2.0
- Velopack: MIT
- QRCoder: MIT
- chiaki-ng: AGPL-3.0 (eşleştirme kodu taşındı; görüntü motoru ilk kullanımda indirilir)
- Microsoft Edge WebView2 SDK: BSD-3-Clause (Sony giriş sayfası için)

### Gizlilik metni

Hesap sistemi e-posta adresi topladığı için yayınladığınız sayfaya kısa bir aydınlatma metni (KVKK) eklemeniz
önerilir. İçeriği:

- **Toplanan veri:** Yalnızca e-posta.
- **Saklama yeri:** Supabase, AB bölgesi.
- **Amaç:** Hesap.
- **Silme talebi:** İletişim adresi.

### Sonraki adım: Android TV katmanı

Yakalama kartı olmadan, çeviriyi TV'de PS5 görüntüsünün üstüne bindirmek için küçük bir Android TV / Google TV
uygulaması planlandı (5. aşama).

PC tarafı hazır: ikinci ekran sunucusunun `/api/durum` ucu her çeviriyi ekrandaki konumuyla birlikte verir.
TV uygulaması bunları "diğer uygulamaların üzerinde göster" izniyle HDMI görüntüsünün üstüne çizecek.

## Hazır yama yayınlamak

Hazır yamalar ayrı bir depoda durur: <https://github.com/ozzinvincible/oyuncevirmen-yamalar>. Uygulama yama listesini
(`katalog.json`) açılışta ve 6 saatte bir okur; yeni ya da değişen yamaları kendiliğinden indirir (oyun sırasında indirmez).
Kullanıcı **Hazır Yamalar → Yamaları Tara ve Güncelle** ile hemen de alabilir.

1. Yama dosyasını (`<oyun-kimligi>.json.gz`, biçim 2) o deponun `yamalar/` klasörüne koyun: GitHub sitesinde
   **Add file → Upload files**, ya da yerel klonda dosyayı kopyalayıp `git push`.
2. **Yamaları yayınla** iş akışı birkaç dakikada `katalog.json`'ı hazırlar ve yamaları `yamalar` sürümüne yükler.
3. Doğrulama: `https://github.com/ozzinvincible/oyuncevirmen-yamalar/releases/download/yamalar/katalog.json`.

Yamayı güncellemek için aynı adla yeni dosyayı koyun; kaldırmak için dosyayı silin (kullanıcılardan da silinir).
`pool-` ile başlayan dosyalar ana yamaya eklenen ek satır havuzlarıdır.
