# couchsubs_native.dll

PS5 Uzaktan Oynatma görüntüsünü uygulamanın içine getiren yerel kütüphane: chiaki-ng'nin bağlantı kısmı (libchiaki)
ve FFmpeg'in H.264 çözücüsü tek DLL'de, statik bağlı. Yalnız Windows'un kendi kütüphanelerine bağlıdır.

- Kaynak: CouchSubs (https://github.com/yorulmazsinan/couchsubs), `windows/native/` — AGPL-3.0-only.
- Bu kopya: CouchSubs v0.1.0-beta.125 Windows paketinden (`CouchSubs-windows-x64.zip`), değiştirilmeden.
- SHA-256: 4a50390366f1163d4669e3503a30b6b7b18176f221ae1f332e3ede9c97eeb57e
- İçindeki bileşenler ve lisansları: chiaki-ng (AGPL-3.0, OpenSSL istisnası), FFmpeg (LGPL), OpenSSL 3 (Apache-2.0),
  nanopb (zlib), Jerasure ve GF-Complete (BSD-3-Clause) ve diğerleri; ayrıntı CouchSubs'ın THIRD-PARTY-NOTICES.md
  dosyasında. Oyun Çevirmen de AGPL-3.0'dır; bu DLL'in tam kaynak kodu yukarıdaki depodadır.
