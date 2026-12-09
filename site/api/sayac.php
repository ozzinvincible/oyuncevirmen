<?php
// Oyun Çevirmen — çevrimiçi kişi sayacı (sunucu/sayac'taki Cloudflare sayacıyla aynı protokol).
//   POST /api/sayac.php/ping  {"id":"<32 haneli rastgele numara>","surum":"1.0.10"} → {"online":..,"day":..}
//   GET  /api/sayac.php/sayi  → saymadan yalnız sayılar
// Saklanan: kurulumun rastgele numarası, ilk ve son görülme zamanı, sürüm ve hangi günler açıldığı.
// Ad, e-posta, IP saklanmaz.
declare(strict_types=1);
header('Content-Type: application/json; charset=utf-8');
header('X-Robots-Tag: noindex');
header('Cache-Control: no-store');

const ONLINE_SEC = 9 * 60;   // uygulama 4 dakikada bir bildirir; iki bildirim kaçarsa çevrimdışı
const DAY_SEC = 24 * 3600;

function reply(int $code, array $body): void {
    http_response_code($code);
    echo json_encode($body, JSON_UNESCAPED_UNICODE);
    exit;
}

function sayac_db(): PDO {
    $dir = dirname(__DIR__, 3) . '/oyuncevirmen-veri';
    if (!is_dir($dir)) @mkdir($dir, 0700, true);
    $pdo = new PDO('sqlite:' . $dir . '/sayac.sqlite');
    $pdo->setAttribute(PDO::ATTR_ERRMODE, PDO::ERRMODE_EXCEPTION);
    $pdo->exec('PRAGMA journal_mode=WAL');
    $pdo->exec('PRAGMA busy_timeout=4000');
    $pdo->exec('CREATE TABLE IF NOT EXISTS kurulum (
        id TEXT PRIMARY KEY,
        ilk INTEGER NOT NULL,
        son INTEGER NOT NULL,
        surum TEXT NOT NULL)');
    $pdo->exec('CREATE INDEX IF NOT EXISTS kurulum_son ON kurulum(son)');
    // Günlük kullanıcı geçmişi (panel grafiği): her kurulum her gün için bir satır.
    $pdo->exec('CREATE TABLE IF NOT EXISTS gun (gun TEXT NOT NULL, id TEXT NOT NULL, PRIMARY KEY (gun, id)) WITHOUT ROWID');
    return $pdo;
}

function counts(PDO $pdo): array {
    $now = time();
    $q = $pdo->prepare('SELECT
        SUM(CASE WHEN son >= ? THEN 1 ELSE 0 END),
        SUM(CASE WHEN son >= ? THEN 1 ELSE 0 END)
        FROM kurulum WHERE son >= ?');
    $q->execute([$now - ONLINE_SEC, $now - DAY_SEC, $now - DAY_SEC]);
    [$online, $day] = $q->fetch(PDO::FETCH_NUM);
    return ['online' => (int)$online, 'day' => (int)$day];
}

try {
    $path = $_SERVER['PATH_INFO'] ?? '';
    if ($path === '') $path = '/' . ($_GET['yol'] ?? '');
    $method = $_SERVER['REQUEST_METHOD'] ?? 'GET';

    if ($path === '/ping' && $method === 'POST') {
        $data = json_decode(file_get_contents('php://input', false, null, 0, 2000) ?: '', true);
        $id = is_array($data) ? (string)($data['id'] ?? '') : '';
        if (!preg_match('/^[a-f0-9]{32}$/', $id)) reply(400, ['error' => 'geçersiz numara']);
        $version = is_array($data) ? (string)($data['surum'] ?? '') : '';
        if (!preg_match('/^[0-9]{1,3}(\.[0-9]{1,4}){0,3}$/', $version)) $version = '';
        $pdo = sayac_db();
        $now = time();
        $pdo->prepare('INSERT INTO kurulum (id, ilk, son, surum) VALUES (?, ?, ?, ?)
            ON CONFLICT(id) DO UPDATE SET son = excluded.son,
            surum = CASE WHEN length(excluded.surum) > 0 THEN excluded.surum ELSE kurulum.surum END')
            ->execute([$id, $now, $now, $version]);
        $pdo->prepare('INSERT OR IGNORE INTO gun (gun, id) VALUES (?, ?)')
            ->execute([(new DateTime('now', new DateTimeZone('Europe/Istanbul')))->format('Y-m-d'), $id]);
        reply(200, counts($pdo));
    }

    if ($path === '/sayi' && $method === 'GET') reply(200, counts(sayac_db()));

    reply(200, ['mesaj' => 'Oyun Çevirmen sayaç sunucusu çalışıyor.']);
} catch (Throwable $e) {
    reply(500, ['error' => 'sunucu hatası']);
}
