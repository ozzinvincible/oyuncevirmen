<?php
// Oyun Çevirmen — topluluk yama havuzu. Oyuncunun uygulaması, hazır yamada olmayan diyalog satırlarını buraya
// gönderir; yama deposundaki günlük iş akışı bunları alıp çevirir ve oyunun ek satır yamasına ekler.
// Saklanan: oyun kimliği, İngilizce satır, kaç kez geldiği, ilk geliş zamanı. Ad, hesap, IP saklanmaz.
declare(strict_types=1);
header('Content-Type: application/json; charset=utf-8');
header('X-Robots-Tag: noindex');
header('Cache-Control: no-store');

const MAX_LINES_PER_POST = 50;
const MIN_LEN = 8;
const MAX_LEN = 300;
const LIMIT_PER_HOUR = 120;
const MAX_ROWS = 500000;
const MAX_FETCH = 5000;

function reply(int $code, array $body): void {
    http_response_code($code);
    echo json_encode($body, JSON_UNESCAPED_UNICODE);
    exit;
}

function data_dir(): string {
    // Webroot dışında: /home/<kullanıcı>/oyuncevirmen-veri (yoksa api klasörünün yanında, erişime kapalı).
    $home = dirname(__DIR__, 3);
    $dir = $home . '/oyuncevirmen-veri';
    if (!is_dir($dir)) @mkdir($dir, 0700, true);
    if (is_dir($dir) && is_writable($dir)) return $dir;
    $dir = __DIR__ . '/.veri';
    if (!is_dir($dir)) {
        @mkdir($dir, 0700, true);
        @file_put_contents($dir . '/.htaccess', "Require all denied\nDeny from all\n");
    }
    return $dir;
}

function db(): PDO {
    $pdo = new PDO('sqlite:' . data_dir() . '/havuz.sqlite');
    $pdo->setAttribute(PDO::ATTR_ERRMODE, PDO::ERRMODE_EXCEPTION);
    $pdo->exec('PRAGMA journal_mode=WAL');
    $pdo->exec('PRAGMA busy_timeout=4000');
    $pdo->exec('CREATE TABLE IF NOT EXISTS satir (
        id INTEGER PRIMARY KEY AUTOINCREMENT,
        oyun TEXT NOT NULL,
        anahtar TEXT NOT NULL,
        metin TEXT NOT NULL,
        sayi INTEGER NOT NULL DEFAULT 1,
        ilk INTEGER NOT NULL,
        UNIQUE(oyun, anahtar))');
    return $pdo;
}

function clean_line(string $s): string {
    $s = str_replace(["\r", "\n", "\t", "\0"], ' ', $s);
    $s = preg_replace('/\s+/u', ' ', $s) ?? '';
    return trim($s);
}

function rate_ok(): bool {
    $ip = $_SERVER['REMOTE_ADDR'] ?? '0';
    $dir = sys_get_temp_dir() . '/oyuncevirmen-havuz';
    @mkdir($dir, 0700, true);
    $file = $dir . '/' . hash('sha256', $ip . 'oc-havuz-tuz');
    $now = time();
    $hits = array_filter(array_map('intval', @file($file, FILE_IGNORE_NEW_LINES) ?: []), fn($t) => $t > $now - 3600);
    if (count($hits) >= LIMIT_PER_HOUR) return false;
    $hits[] = $now;
    @file_put_contents($file, implode("\n", $hits), LOCK_EX);
    return true;
}

try {
    $method = $_SERVER['REQUEST_METHOD'] ?? 'GET';

    if ($method === 'GET') {
        $after = max(0, (int)($_GET['sonra'] ?? 0));
        $count = min(MAX_FETCH, max(1, (int)($_GET['adet'] ?? 1000)));
        $pdo = db();
        $q = $pdo->prepare('SELECT id, oyun, metin, sayi FROM satir WHERE id > ? ORDER BY id LIMIT ?');
        $q->bindValue(1, $after, PDO::PARAM_INT);
        $q->bindValue(2, $count, PDO::PARAM_INT);
        $q->execute();
        $rows = $q->fetchAll(PDO::FETCH_ASSOC);
        foreach ($rows as &$r) { $r['id'] = (int)$r['id']; $r['sayi'] = (int)$r['sayi']; }
        $last = $rows ? end($rows)['id'] : $after;
        $total = (int)$pdo->query('SELECT COUNT(*) FROM satir')->fetchColumn();
        reply(200, ['satirlar' => $rows, 'son' => $last, 'toplam' => $total]);
    }

    if ($method !== 'POST') reply(405, ['ok' => false, 'mesaj' => 'Yalnız GET ve POST.']);

    $raw = file_get_contents('php://input', false, null, 0, 64000);
    $data = json_decode($raw ?: '', true);
    if (!is_array($data)) reply(400, ['ok' => false, 'mesaj' => 'JSON bekleniyor.']);

    $game = (string)($data['oyun'] ?? '');
    if (!preg_match('/^[a-z0-9][a-z0-9-]{0,80}$/', $game)) reply(400, ['ok' => false, 'mesaj' => 'Oyun kimliği geçersiz.']);
    $lines = $data['satirlar'] ?? [];
    if (!is_array($lines) || count($lines) === 0) reply(400, ['ok' => false, 'mesaj' => 'Satır yok.']);
    if (!rate_ok()) reply(429, ['ok' => false, 'mesaj' => 'Çok sık gönderim.']);

    $pdo = db();
    $total = (int)$pdo->query('SELECT COUNT(*) FROM satir')->fetchColumn();
    if ($total >= MAX_ROWS) reply(200, ['ok' => true, 'alinan' => 0, 'mesaj' => 'Havuz dolu.']);

    $ins = $pdo->prepare('INSERT INTO satir (oyun, anahtar, metin, ilk) VALUES (?, ?, ?, ?)
        ON CONFLICT(oyun, anahtar) DO UPDATE SET sayi = sayi + 1');
    $taken = 0;
    $pdo->beginTransaction();
    foreach (array_slice($lines, 0, MAX_LINES_PER_POST) as $line) {
        if (!is_string($line)) continue;
        $text = clean_line($line);
        $len = mb_strlen($text);
        if ($len < MIN_LEN || $len > MAX_LEN) continue;
        if (count(preg_split('/\s+/u', $text)) < 3) continue;
        if (!preg_match('/\p{L}/u', $text)) continue;
        $key = hash('sha256', mb_strtolower(preg_replace('/[^\p{L}\p{N}]+/u', ' ', $text) ?? $text));
        $ins->execute([$game, $key, $text, time()]);
        $taken++;
    }
    $pdo->commit();
    reply(200, ['ok' => true, 'alinan' => $taken]);
} catch (Throwable $e) {
    reply(500, ['ok' => false, 'mesaj' => 'Sunucu hatası.']);
}
