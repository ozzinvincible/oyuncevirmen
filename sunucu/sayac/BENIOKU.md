# Çevrimiçi kişi sayacı (Cloudflare Workers)

Ana ekrandaki "Şu an X kişi Oyun Çevirmen kullanıyor · son 24 saatte Y kişi" satırının sunucusu.

## Ne gönderilir?

Uygulama açıkken 4 dakikada bir yalnız kurulumda rastgele üretilmiş 32 haneli bir numara gönderilir.
Ad, e-posta, IP adresi ya da donanım bilgisi saklanmaz.

## Yayınlama (bir kez, ~5 dakika)

1. [dash.cloudflare.com](https://dash.cloudflare.com/sign-up) adresinden ücretsiz hesap açın.
2. Bu klasörde bir komut satırı açıp çalıştırın:

   ```powershell
   npx wrangler login
   npx wrangler deploy
   ```

   `login` tarayıcıda Cloudflare'e giriş ister. `deploy` bitince şuna benzer bir adres yazar:
   `https://oyuncevirmen-sayac.<hesap-adınız>.workers.dev`
3. Bu adresi uygulamaya verin; iki yol var:
   - GitHub'da depo → **Settings → Secrets and variables → Actions → Variables** → `COUNTER_URL` = adres.
     Sonraki sürümler (etiketle yayımlananlar) sayacı kendiliğinden kullanır.
   - Ya da `src/OyunCevirmen.App/CounterConfig.cs` içindeki `Url` sabitine yazın.
4. Denemek için tarayıcıda `https://…workers.dev/sayi` adresini açın: `{"online":0,"day":0}` gibi bir yanıt gelmeli.

## Sınırlar

Ücretsiz planda günde 100.000 istek var. Uygulama 4 dakikada bir bildirdiği için bu, günün tamamında açık kalan
yaklaşık 270 kullanıcıya denk gelir (çoğu kişi uygulamayı yalnız oynarken açtığından gerçekte çok daha fazlası).
Sınır aşılırsa sayaç o günün kalanında görünmez, uygulamanın başka hiçbir işi etkilenmez. Daha fazlası için
Cloudflare'in aylık 5 dolarlık Workers Paid planı yeterlidir.
