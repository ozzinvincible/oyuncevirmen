# Topluluk yama havuzu — tasarım

Tarih: 2026-12-09 · Durum: yayıncı onayladı ("hepsini benim için yap, bana sormadan bitir"), ücret çıkmaması şart.

## Amaç

Oyuncu yaması olan bir oyunda yamada olmayan bir diyalogla karşılaşınca o satır ortak havuza gider; her gün
toplanan satırlar iyi bir modelle çevrilip oyunun ek satır yamasına (`pool-<oyun>.json.gz`) eklenir ve herkese
dağıtılır. Böylece yamalar oynandıkça büyür.

## Kesin kurallar

- **Hiç ücret yok.** Kart tanımlı hiçbir hizmet kullanılmaz; ücretsiz sınır dolarsa iş o gün durur, ertesi gün sürer.
- Giden yalnız İngilizce satır ve oyunun kimliği; ad, hesap, IP saklanmaz (hız sınırı için IP'nin tuzlu özeti
  bir saat tutulur). Ayarlardan kapatılabilir (varsayılan açık).
- Yalnız yaması olan (depoda bulunan) oyunlar; yeni oyun yaması sıfırdan başlatılmaz.
- Oyuncunun kendi (yerel model) çevirisi havuza girmez; çeviri merkezde tek elden yapılır (yayıncının seçimi: yol 2).

## Parçalar

1. **Toplama servisi** `oyuncevirmen.com/api/havuz.php` (mevcut cPanel hostingi; yeni hesap/kart yok):
   - `POST {oyun, satirlar[], surum}` → oyun kimliği `^[a-z0-9][a-z0-9-]{0,80}$`, en çok 50 satır, satır 8–300
     karakter ve en az 3 kelime; aynı IP'den saatte en çok 120 gönderim; aynı satır yeni kayıt açmaz, sayısı artar.
   - `GET ?sonra=<id>&adet=<n>` → `{satirlar:[{id,oyun,metin,sayi}], son}`. Herkese açık (yalnız oyun diyaloğu).
   - Veri webroot dışında SQLite'ta (`~/oyuncevirmen-veri/havuz.sqlite`); 500.000 satırı geçerse yeni kayıt kabul edilmez.
2. **Uygulama:** canlı çeviride hazır yamada olmayan ve motorla çevrilen satırın gövdesi (konuşmacı adı atılmış)
   kuyruğa girer; yüklü yama depodaki bir oyunsa 5 dakikada bir ya da 50 satırda bir toplu gönderilir. Bozuk OCR,
   kısa satır ve aynı oturumda tekrar gönderilmez. Hazır Yamalar sekmesinde "Yamada olmayan satırları ortak
   havuza gönder" seçeneği.
3. **Günlük iş akışı** (yama deposu, `havuz.yml`, her gün 03:00 TSİ + elle):
   - Servisten `havuz-imleci.txt`'den sonraki satırları alır; oyunun ana yamasında ve havuzunda zaten olanları atar.
   - **Gemini** (`gemini-flash-latest`, AI Studio'nun ücretsiz anahtarı, depo sırrı `GEMINI_API_KEY`) ile 40'lık
     gruplar halinde, oyunun adı ve altyazı üslubuyla çevirir; günde en çok 120 istek, dakikada ~8. Sır yoksa ya da
     çeviri hata verirse imleç ilerlemez, satırlar havuzda bekler.
   - Sayı/uzunluk/tekrar denetimini geçemeyen çeviri atılır.
   - `yamalar/pool-<oyun>.json.gz` (biçim 1, `entries` İngilizce→Türkçe, başlık "<Oyun> (ek satırlar)") güncellenir,
     imleç kaydedilir, gönderilir ve "Yamaları yayınla" iş akışı tetiklenir → kullanıcılara iner.

## Yaklaşımlar

- Toplama: Cloudflare Worker (hesap/giriş yok) yerine mevcut PHP hostingi seçildi (Claude'un kararı, ek hesap gerekmediği için).
- Çeviri: önce anahtarsız GitHub Models denendi; servis 16 Haziran 2026'dan beri yeni kullanıcılara kapalı olduğu
  için (istek "OK" döndürüyor) Gemini'nin ücretsiz anahtarına geçildi. Anahtarı yayıncı ekler.
