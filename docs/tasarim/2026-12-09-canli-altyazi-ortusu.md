# Canlı altyazı: çerçeveyi örten anında kutu, hızlandırma ve otomatik altyazı bulma

Tarih: 2026-12-09 · Hedef sürüm: kullanıcı belirler (1.0.14'ten sonraki)

## Amaç ve neden

PC'de canlı altyazı açıkken oyunda İngilizce altyazı belirince önce İngilizce görünüyor, kısa süre sonra Türkçe kutu
geliyor; kutu da yalnızca İngilizce satırları örtüyor, oyunun altyazı çerçevesini (kenarı, konuşan adı) değil.
Kullanıcı İngilizceyi hiç görmek istemiyor: altyazı belirdiği anda oyunun altyazı çerçevesinin tamamı örtülsün,
Türkçe yazı hazır olunca kutuya dolsun. Ayrıca altyazı alanını elle çizmek zorunda kalmasın, uygulama bulsun.

Başarı: hazır yaması olan oyunda İngilizce neredeyse hiç görünmez; yaması olmayanda İngilizce en geç ~0,25 sn içinde
örtülür, Türkçe model bitince gelir. Kutu oyunun çerçevesine benzer, taşmaz, titremez.

## Hedefler

1. **Anında örtü:** Yeni altyazının görüldüğü ilk karede (kararlı sayılmasını beklemeden) altyazı çerçevesi dolu
   kutuyla örtülür; içinde küçük "…" yazı-geliyor işareti yanar; Türkçe gelince yerine geçer.
2. **Bütün çerçeve:** Kutu, yazının çevresindeki düz zemini kenarına kadar bulup (oyunun altyazı paneli) onu örter;
   konuşan adı da içinde kalır. Çerçeve bulunamazsa (yazı doğrudan sahnenin üstündeyse) yazının çevresini örter.
3. **Hızlandırma:** Canlı okuma saniyede 4 yerine 8 kare (ayar: `LiveFps` varsayılanı 8); çeviri ilk karede başlar
   (önden çeviri bugün de var, korunur).
4. **OCR hatasına dayanıklı yama eşleşmesi:** Yamada birebir bulunmayan satır, okuma hatalarını tolere eden gevşek
   anahtarla da aranır (`l/I/1`, `O/0`, `rn/m`, noktalama, boşluk farkları). Bulunursa anında yamadan gelir.
5. **Her zaman örten zemin, kullanıcının yazısı:** Örtü iki katmandır. Alttaki zemin katmanı İngilizceyi her
   durumda tamamen gizler: %100 dolu, stilin saydamlık ayarından bağımsız (Sinema gibi zeminsiz stillerde de).
   Zemin rengi oyunun panel renginden örneklenir (oyuna benzesin); köşe yuvarlaklığı hafif. Üstteki Türkçe yazının
   rengi, yazı tipi, kalınlığı, dış çizgisi, gölgesi ve konuşan adı rengi kullanıcının seçtiği altyazı stilinden
   gelir. Türkçe yazı kutuya sığmazsa sığana kadar küçültülür (taşma yok).
6. **Konuşan adı kendi satırında:** Çeviri "AD: söz" ise ad üstte, renkli (stilin konuşan rengi), söz altında.
7. **Basılı tutunca aslı:** Bir kısayol basılı tutulurken kutular gizlenir, İngilizce görünür; bırakınca geri gelir.
   Varsayılan kısayol: `Ctrl+Alt+Boşluk` (Kısayollar sayfasında değiştirilebilir).
8. **Gecikme ölçümü:** Her altyazıda "İngilizce açıkta kalma süresi" (ilk görülme → örtü) ve "Türkçe gelme süresi"
   (ilk görülme → Türkçe) ölçülür; son 20 altyazının ortalaması ana sayfadaki istatistik alanında görünür, günlüğe
   dakikalık özet yazılır.
9. **Daktilo efekti:** Harf harf yazılan altyazıda örtü ilk harflerle gelir; kutunun boyu yazı uzadıkça yalnız
   büyür (küçülüp titremez); Türkçe yazı tamamlanınca dolar.
10. **Otomatik altyazı bulma:** "Görünüm & Altyazı" sayfasının en üstünde "Altyazı alanı" kartı: "Altyazıyı otomatik
    bul" anahtarı (varsayılan açık, çizilmiş alan yoksa) ve "Alanı kendim çiz" düğmesi, bulunan/çizilen alanın küçük
    önizlemesi ve durumu ("Bulundu: ekranın alt ortası" / "Aranıyor…").
11. **Hazır stil hatası:** Hazır stil seçilince ayrı altyazı penceresinin arka plan koyuluğu ve yazı boyutu da stile
    göre değişir (bugün değişmiyor).

## Hedef dışı

- Oyunun belleğinden metin okuma (LunaTranslator gibi "hook"): "oyunun belleğine dokunmuyoruz, ban riski yok"
  sözümüzle çelişir; yapılmaz.
- PS5 (Remote Play) akışı bu işin konusu değil; değişiklikler orada da çalışır ama ayrıca ayarlanmaz.
- Tam ekran çeviri (Ctrl+F10) kutularına dokunulmaz.

## İstenmeyenler

- Altyazı yokken ekranda boş kutu/şerit kalması.
- Kutunun her karede boy değiştirip titremesi.
- Hızlandırmanın oyunu kasması: canlı döngünün işlemci kullanımı GTA VI'da bugünkü %0,4 düzeyinden belirgin artmamalı
  (hedef < %1,5).

## Yaklaşımlar

1. **Önce anında örtü, sonra yazı (seçilen).** İngilizce çevirinin hızından bağımsız gizlenir. Bedeli: daktilo
   altyazılarda kısa bir an boş kutu.
2. Yalnız hızlandırma, örtü yok: yamada olmayan satırda İngilizce yine yarım-bir saniye görünür. Reddedildi.
3. Bulanık (buzlu cam) örtü: harflerin gölgesi seçilir, okunurluk düşer. Reddedildi.

Kutunun neyi örteceği için seçenekler: (A) oyunun bütün altyazı çerçevesi — **seçilen**; (B) çizilen okuma alanının
tamamı — reddedildi (ekranın büyük kısmını kapatır).

## Kararlaştırılan "nasıl"

- **Çerçeve bulma (yeni, Core):** Okunan karede yazı satırlarının birleşik kutusundan başlanır. Kutunun dört yanına
  doğru şerit şerit genişlenir; genişleyen şeridin pikselleri satırların arkasındaki zeminin rengine (yazı dışı
  piksellerin ortancası) yakın ve düz (düşük sapma) olduğu sürece devam edilir. Kenarda belirgin bir renk/parlaklık
  sıçraması (çerçeve çizgisi) varsa onu da içine alıp durur. Üst sınır: okuma alanının dışına çıkmaz, en fazla
  satır kutusunun 3 katı yükseklik ve ekran genişliğinin %95'i. Zemin düz değilse (sahne görüntüsü) yazı kutusu +
  küçük pay döner. Saf işlev: `PanelFinder.Find(Frame, TextBox textBox) → (TextBox panel, Color background)`;
  piksel girdisiyle birim testlenir.
- **Örtü akışı (AppController.LiveLoopAsync):** Okumada yeni metin (son gösterilenden farklı, 3+ harf) görülür
  görülmez, çeviri beklenmeden katmana `ShowCover(panel, color)` gider: dolu kutu + "…" işareti. Türkçe gelince aynı
  kutuya yazılır (`ShowSubtitle` örtüyü yeniden kullanır; kutu yerinde kalır, yalnız yazı söner/yanar). Metin
  kaybolunca bugünkü kural sürer (en az gösterme süresi, sonra kalkar); hiç Türkçe gelmeden metin kaybolursa örtü
  hemen kalkar.
- **Kutu boyutu kararlılığı:** Aynı altyazı sürerken kutu yalnızca büyüyebilir; yeni altyazıda sıfırdan hesaplanır.
- **Yazının sığması:** Yazı boyutu satır yüksekliğinden hesaplanır (bugünkü gibi); kutunun içine sığmazsa %10'luk
  adımlarla küçültülür (en az 12 px); hâlâ sığmazsa kutu aşağı doğru büyür.
- **Gevşek yama anahtarı (PackLibrary):** Paket yüklenirken düz metin anahtarlı yamalar için ikinci bir sözlük:
  `LooseKey(text)` = küçük harf, harf/rakam dışı her şey silinir, karışan karakterler tek biçime indirilir
  (`0→o, 1→l, i→l, |→l, rn→m, vv→w`). Birebir bulunamazsa önce bu sözlük denenir. Anahtarları önceden şifrelenmiş
  (hash) yamalarda gevşek sözlük kurulamaz; onlarda bugünkü davranış sürer. Bellek artışı ölçülür; GTA VI
  yamasında (639 bin satır) +%40'ı geçerse gevşek sözlük yalnız 160 harften kısa satırlar için kurulur.
- **Kısayol:** `HotkeyShowOriginal` ayarı; basılı tutma, düşük seviyeli klavye kancasıyla değil, mevcut kısayol
  altyapısı nasıl çalışıyorsa onunla (basma → gizle, bırakma → göster). Altyapı bırakmayı bildirmiyorsa: basınca
  3 sn gizle (yedek davranış).
- **Otomatik alan bulma:** Canlı altyazı açık ve alan çizilmemişken (ya da "otomatik bul" açıkken) her 1 sn'de bir
  oyun ekranının alt %50'si okunur; `StoryFilter`'dan geçen (konuşma/cümle) gruplar toplanır. Aynı bölgede 2 ayrı
  altyazı görülünce o bölgenin birleşimi (+pay) okuma alanı olarak kilitlenir ve oyunun profiline kaydedilir;
  ondan sonra normal hızlı döngü yalnız o alanı okur. 60 sn hiç altyazı görülmezse arama yeniden başlar. Kullanıcı
  alanı çizerse otomatik bulma o oyun için kapanır.
- **Hazır stil:** Stil listesine pencere için koyuluk eklenir: stilin `BackgroundOpacity`'si 0 ise pencere koyuluğu
  0, değilse stilinkiyle aynı. Yazı boyutu için her hazır stile önerilen pencere yazı boyutu eklenir (Koyu bant 46,
  Sinema 52, Klasik sarı 50, Yarı saydam 46, diğerleri 48); stil seçilince pencere yazı boyutu buna gelir.
  *(Benim kararım: bugün stiller "boyut ve yer değişmez" diye tasarlanmıştı; kullanıcı boyutun da değişmesini
  istediği için pencere yazı boyutu stile bağlanıyor, oyundaki altyazının ölçeği yine kullanıcıda kalıyor.)*

## Kurucuya kalanlar

- `PanelFinder` eşik değerleri (renk yakınlığı, sapma) — örnek oyun ekranlarıyla (`yayin/forum/01-oyun-en.jpg` ve
  `--covertest`) ayarlanır.
- "…" işaretinin çizimi (üç nokta, hafif nabız animasyonu).
- Gecikme sayılarının ana sayfadaki yerleşimi (mevcut istatistik kartının bir satırı).

## Doğrulama

- Birim testleri: `PanelFinder` (düz panel, kenar çizgili panel, sahne üstü yazı), `LooseKey`/gevşek yama araması
  (OCR hatalı satır yamadan gelir; şifreli yamada davranış değişmez), kutu-yalnız-büyür kuralı, otomatik alan
  kilitleme (2 altyazı → kilit; 60 sn boş → yeniden arama), hazır stilin pencere ayarlarını değiştirmesi.
- `--covertest` ile örnek ekranda çerçevenin tamamen örtüldüğü görüntü.
- Tüm testler geçer; derleme uyarısız.
