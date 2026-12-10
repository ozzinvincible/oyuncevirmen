<?php
// Oyun Çevirmen — yönetim panelinin verisi (index.php ve aktif.php ortak kullanır).
// Bu klasör cPanel "Dizin Gizliliği" ile şifrelenir; şifresiz açılmamalı.
declare(strict_types=1);

const REPO = 'ozzinvincible/oyuncevirmen';
const YAMA_REPO = 'ozzinvincible/oyuncevirmen-yamalar';
const ONLINE_SEC = 540; // api/sayac.php ile aynı: 9 dakikadır bildirim yoksa çevrimdışı

function veri_dir(): string { return dirname(__DIR__, 3) . '/oyuncevirmen-veri'; }
function tz(): DateTimeZone { static $tz; return $tz ??= new DateTimeZone('Europe/Istanbul'); }

function open_db(string $path): ?PDO {
    if (!is_file($path)) return null;
    $pdo = new PDO('sqlite:' . $path);
    $pdo->setAttribute(PDO::ATTR_ERRMODE, PDO::ERRMODE_EXCEPTION);
    $pdo->exec('PRAGMA busy_timeout=4000');
    return $pdo;
}

function has_col(PDO $db, string $table, string $col): bool {
    return in_array($col, array_column($db->query("PRAGMA table_info($table)")->fetchAll(PDO::FETCH_ASSOC), 'name'), true);
}

/** Saatte bir yenilenen önbellekli HTTP GET (GitHub'ın saatlik sınırına takılmamak için). */
function cached_get(string $url, string $file, int $ttl = 3600): ?string {
    if (is_file($file) && filemtime($file) > time() - $ttl) return file_get_contents($file) ?: null;
    $ctx = stream_context_create(['http' => ['timeout' => 10, 'header' => "User-Agent: OyunCevirmen-panel\r\nAccept: application/vnd.github+json\r\n"]]);
    $body = @file_get_contents($url, false, $ctx);
    if ($body !== false && $body !== '') { @file_put_contents($file, $body, LOCK_EX); return $body; }
    return is_file($file) ? (file_get_contents($file) ?: null) : null;
}

/** Şu an açık kurulumlar ve anlık sayılar (aktif.php her 15 saniyede bunu döndürür). */
function live_data(): array {
    $now = time();
    $out = ['now' => $now, 'online' => 0, 'day' => 0, 'active' => []];
    $db = open_db(veri_dir() . '/sayac.sqlite');
    if (!$db) return $out;
    $q = $db->prepare('SELECT SUM(son >= ?), SUM(son >= ?) FROM kurulum');
    $q->execute([$now - ONLINE_SEC, $now - 86400]);
    [$out['online'], $out['day']] = array_map('intval', $q->fetch(PDO::FETCH_NUM));
    $email = has_col($db, 'kurulum', 'eposta') ? 'eposta' : "''";
    $session = has_col($db, 'kurulum', 'oturum') ? 'oturum' : '0';
    $q = $db->prepare("SELECT id, $email, surum, ilk, son, $session FROM kurulum WHERE son >= ? ORDER BY son DESC LIMIT 500");
    $q->execute([$now - ONLINE_SEC]);
    foreach ($q->fetchAll(PDO::FETCH_NUM) as [$id, $mail, $ver, $first, $last, $start]) {
        $out['active'][] = ['id' => substr((string)$id, 0, 6), 'eposta' => (string)$mail, 'surum' => (string)$ver,
                            'ilk' => (int)$first, 'son' => (int)$last, 'oturum' => (int)$start ?: (int)$last];
    }
    return $out;
}

/** Panelin bütün verisi. */
function panel_data(): array {
    $veri = veri_dir();
    $tz = tz();
    $now = time();
    $errors = [];

    // --- Kullanıcılar ---
    $u = ['week' => 0, 'month' => 0, 'total' => 0, 'new7' => 0, 'new30' => 0];
    $versions = [];
    $daily = [];
    try {
        if ($db = open_db($veri . '/sayac.sqlite')) {
            $q = $db->prepare('SELECT SUM(son >= ?), SUM(son >= ?), COUNT(*), SUM(ilk >= ?), SUM(ilk >= ?) FROM kurulum');
            $q->execute([$now - 7 * 86400, $now - 30 * 86400, $now - 7 * 86400, $now - 30 * 86400]);
            [$u['week'], $u['month'], $u['total'], $u['new7'], $u['new30']] = array_map('intval', $q->fetch(PDO::FETCH_NUM));
            $q = $db->prepare("SELECT CASE WHEN surum = '' THEN 'bilinmiyor' ELSE surum END v, COUNT(*) c FROM kurulum WHERE son >= ? GROUP BY v");
            $q->execute([$now - 30 * 86400]);
            $versions = $q->fetchAll(PDO::FETCH_KEY_PAIR);
            uksort($versions, fn($a, $b) => version_compare((string)$b, (string)$a));
            $q = $db->prepare('SELECT gun, COUNT(*) FROM gun WHERE gun >= ? GROUP BY gun');
            $q->execute([(new DateTime('-29 days', $tz))->format('Y-m-d')]);
            $daily = $q->fetchAll(PDO::FETCH_KEY_PAIR);
        } else $errors[] = 'Sayaç henüz hiç bildirim almadı (uygulamanın sayaçlı sürümü kurulunca dolar).';
    } catch (Throwable $e) { $errors[] = 'Sayaç okunamadı.'; }

    $days = [];
    for ($i = 29; $i >= 0; $i--) {
        $d = new DateTime("-$i days", $tz);
        $days[] = ['d' => $d->format('d.m'), 'c' => (int)($daily[$d->format('Y-m-d')] ?? 0)];
    }

    // --- İndirmeler (GitHub) ---
    $dl = ['setup' => 0, 'update' => 0, 'releases' => []];
    $json = cached_get('https://api.github.com/repos/' . REPO . '/releases?per_page=100', $veri . '/github-surumler.json');
    $rel = $json ? json_decode($json, true) : null;
    if (is_array($rel) && array_is_list($rel)) {
        foreach ($rel as $r) {
            $setup = 0; $upd = 0;
            foreach ($r['assets'] ?? [] as $a) {
                $name = (string)$a['name'];
                if (str_ends_with($name, 'Setup.exe')) $setup += (int)$a['download_count'];
                elseif (str_ends_with($name, '.nupkg')) $upd += (int)$a['download_count'];
            }
            $dl['setup'] += $setup; $dl['update'] += $upd;
            $date = $r['published_at'] ? (new DateTime($r['published_at']))->setTimezone($tz)->format('d.m.Y H:i') : '';
            $dl['releases'][] = ['tag' => (string)$r['tag_name'], 'date' => $date, 'setup' => $setup, 'update' => $upd];
        }
    } else $errors[] = 'GitHub indirme sayıları alınamadı (bir saat sonra yeniden denenir).';
    $latest = ltrim((string)($dl['releases'][0]['tag'] ?? ''), 'v');

    // --- Topluluk havuzu ---
    // Gece çeviri iş akışı her çalışmada havuz-durum.json yazar: imleç (çevrilen yere kadar) ve birikimli sayılar.
    $pool = ['total' => 0, 'pending' => 0, 'done' => 0, 'translated' => 0, 'ready' => 0, 'dropped' => 0, 'last' => '', 'run' => null, 'games' => []];
    $cursor = 0;
    $st = json_decode((string)cached_get('https://raw.githubusercontent.com/' . YAMA_REPO . '/main/havuz-durum.json', $veri . '/havuz-durum.json', 300), true);
    if (is_array($st)) {
        $cursor = (int)($st['imlec'] ?? 0);
        $pool['translated'] = (int)($st['cevrilen'] ?? 0);
        $pool['ready'] = (int)($st['hazir'] ?? 0);
        $pool['dropped'] = (int)($st['elenen'] ?? 0);
        $pool['done'] = $pool['translated'] + $pool['ready'];
        $last = (int)($st['son_calisma'] ?? 0);
        $pool['last'] = $last ? (new DateTime('@' . $last))->setTimezone($tz)->format('d.m.Y H:i') : '';
        $pool['run'] = is_array($st['son'] ?? null) ? $st['son'] : null;
    } else {
        $cursor = (int)trim((string)cached_get('https://raw.githubusercontent.com/' . YAMA_REPO . '/main/havuz-imleci.txt', $veri . '/havuz-imleci.txt', 300));
    }
    $gameStat = is_array($st['oyunlar'] ?? null) ? $st['oyunlar'] : [];
    try {
        if ($db = open_db($veri . '/havuz.sqlite')) {
            $q = $db->prepare('SELECT oyun, COUNT(*), SUM(id > ?), SUM(sayi) FROM satir GROUP BY oyun ORDER BY COUNT(*) DESC');
            $q->execute([$cursor]);
            foreach ($q->fetchAll(PDO::FETCH_NUM) as [$g, $c, $p, $s]) {
                $gs = is_array($gameStat[$g] ?? null) ? $gameStat[$g] : [];
                $pool['games'][] = ['id' => (string)$g, 'count' => (int)$c, 'pending' => (int)$p, 'seen' => (int)$s,
                                    'done' => (int)($gs['cevrilen'] ?? 0) + (int)($gs['hazir'] ?? 0)];
                $pool['total'] += (int)$c; $pool['pending'] += (int)$p;
            }
        }
    } catch (Throwable $e) { $errors[] = 'Havuz okunamadı.'; }

    // --- Yamalar ---
    $packs = [];
    $kat = cached_get('https://github.com/' . YAMA_REPO . '/releases/download/yamalar/katalog.json', $veri . '/katalog.json', 3600);
    $k = $kat ? json_decode($kat, true) : null;
    if (is_array($k)) foreach ($k['yamalar'] ?? [] as $p)
        $packs[] = ['baslik' => (string)($p['baslik'] ?? ''), 'id' => (string)($p['id'] ?? ''), 'mb' => round(((int)($p['boyut'] ?? 0)) / 1048576, 1)];

    $vlist = [];
    foreach ($versions as $v => $c) $vlist[] = ['v' => (string)$v, 'c' => (int)$c];

    return [
        'saat' => (new DateTime('now', $tz))->format('d.m.Y H:i'),
        'users' => $u, 'daily' => $days, 'versions' => $vlist, 'latest' => $latest,
        'live' => live_data(), 'dl' => $dl, 'pool' => $pool, 'packs' => $packs, 'errors' => $errors,
    ];
}
