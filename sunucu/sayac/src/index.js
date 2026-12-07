// Oyun Çevirmen çevrimiçi sayacı.
//
// Uygulama açıkken birkaç dakikada bir POST /ping {"id":"<32 haneli rastgele numara>"} gönderir ve
// {"online": şu an açık olanlar, "day": son 24 saatte açanlar} yanıtını alır. Numara kurulumda rastgele üretilir;
// ad, e-posta, IP ya da donanım bilgisi saklanmaz. GET /sayi saymadan yalnız sayıları döndürür.
//
// Tüm sayım tek bir Durable Object'te yapılır: numaralar bellekte tutulur (sayım satır okumadan yapılır),
// SQLite'a yalnız "son görülme" yazılır ki nesne uykudan uyanınca kaldığı yerden devam etsin.

import { DurableObject } from "cloudflare:workers";

const ONLINE_MS = 9 * 60 * 1000; // uygulama 4 dakikada bir bildirir; iki bildirim kaçarsa çevrimdışı sayılır
const DAY_MS = 24 * 60 * 60 * 1000;

export class Sayac extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    this.sql = ctx.storage.sql;
    this.sql.exec("CREATE TABLE IF NOT EXISTS seen (id TEXT PRIMARY KEY, last INTEGER NOT NULL)");
    this.seen = new Map();
    const since = Date.now() - DAY_MS;
    for (const row of this.sql.exec("SELECT id, last FROM seen WHERE last >= ?", since)) {
      this.seen.set(row.id, row.last);
    }
    this.lastCleanup = 0;
  }

  counts(now) {
    let online = 0;
    let day = 0;
    for (const [id, last] of this.seen) {
      if (last < now - DAY_MS) {
        this.seen.delete(id);
        continue;
      }
      day++;
      if (last >= now - ONLINE_MS) online++;
    }
    return { online, day };
  }

  async ping(id) {
    const now = Date.now();
    if (id) {
      this.seen.set(id, now);
      this.sql.exec(
        "INSERT INTO seen (id, last) VALUES (?, ?) ON CONFLICT(id) DO UPDATE SET last = excluded.last",
        id,
        now,
      );
    }
    if (now - this.lastCleanup > 60 * 60 * 1000) {
      this.lastCleanup = now;
      this.sql.exec("DELETE FROM seen WHERE last < ?", now - DAY_MS);
    }
    return this.counts(now);
  }
}

function json(body, status = 200) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "content-type": "application/json; charset=utf-8", "cache-control": "no-store" },
  });
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    const stub = env.SAYAC.get(env.SAYAC.idFromName("genel"));

    if (url.pathname === "/ping" && request.method === "POST") {
      let id = "";
      try {
        const body = await request.json();
        id = String(body?.id ?? "");
      } catch {
        return json({ error: "geçersiz istek" }, 400);
      }
      if (!/^[a-f0-9]{32}$/.test(id)) return json({ error: "geçersiz numara" }, 400);
      return json(await stub.ping(id));
    }

    if (url.pathname === "/sayi" && request.method === "GET") {
      return json(await stub.ping(null));
    }

    return new Response("Oyun Çevirmen sayaç sunucusu çalışıyor.", {
      headers: { "content-type": "text/plain; charset=utf-8" },
    });
  },
};
