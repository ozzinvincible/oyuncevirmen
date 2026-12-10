<?php
// Oyun Çevirmen — yönetim paneli: kullanıcı sayıları, sürümler, indirmeler, topluluk havuzu.
// Bu klasör cPanel "Dizin Gizliliği" ile şifrelenir; şifresiz açılmamalı.
declare(strict_types=1);
header('Content-Type: text/html; charset=utf-8');
header('X-Robots-Tag: noindex, nofollow');
header('Cache-Control: no-store');
header("Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; img-src data:");

const REPO = 'ozzinvincible/oyuncevirmen';
const YAMA_REPO = 'ozzinvincible/oyuncevirmen-yamalar';

$veri = dirname(__DIR__, 3) . '/oyuncevirmen-veri';
$tz = new DateTimeZone('Europe/Istanbul');
$now = time();

function h($s): string { return htmlspecialchars((string)$s, ENT_QUOTES, 'UTF-8'); }
function n($v): string { return number_format((int)$v, 0, ',', '.'); }

function open_db(string $path): ?PDO {
    if (!is_file($path)) return null;
    $pdo = new PDO('sqlite:' . $path);
    $pdo->setAttribute(PDO::ATTR_ERRMODE, PDO::ERRMODE_EXCEPTION);
    $pdo->exec('PRAGMA busy_timeout=4000');
    return $pdo;
}

/** Saatte bir yenilenen önbellekli HTTP GET (GitHub'ın saatlik sınırına takılmamak için). */
function cached_get(string $url, string $file, int $ttl = 3600): ?string {
    if (is_file($file) && filemtime($file) > time() - $ttl) return file_get_contents($file) ?: null;
    $ctx = stream_context_create(['http' => ['timeout' => 10, 'header' => "User-Agent: OyunCevirmen-panel\r\nAccept: application/vnd.github+json\r\n"]]);
    $body = @file_get_contents($url, false, $ctx);
    if ($body !== false && $body !== '') { @file_put_contents($file, $body, LOCK_EX); return $body; }
    return is_file($file) ? (file_get_contents($file) ?: null) : null;
}

$errors = [];

// --- Kullanıcılar ---
$u = ['online' => 0, 'day' => 0, 'week' => 0, 'month' => 0, 'total' => 0, 'new7' => 0, 'new30' => 0];
$versions = [];
$daily = [];
try {
    if ($db = open_db($veri . '/sayac.sqlite')) {
        $q = $db->prepare('SELECT
            SUM(son >= ?), SUM(son >= ?), SUM(son >= ?), SUM(son >= ?), COUNT(*), SUM(ilk >= ?), SUM(ilk >= ?) FROM kurulum');
        $q->execute([$now - 540, $now - 86400, $now - 7 * 86400, $now - 30 * 86400, $now - 7 * 86400, $now - 30 * 86400]);
        $r = $q->fetch(PDO::FETCH_NUM);
        [$u['online'], $u['day'], $u['week'], $u['month'], $u['total'], $u['new7'], $u['new30']] = array_map('intval', $r);
        $q = $db->prepare("SELECT CASE WHEN surum = '' THEN 'bilinmiyor' ELSE surum END v, COUNT(*) c FROM kurulum WHERE son >= ? GROUP BY v");
        $q->execute([$now - 30 * 86400]);
        $versions = $q->fetchAll(PDO::FETCH_KEY_PAIR);
        uksort($versions, fn($a, $b) => version_compare((string)$b, (string)$a));
        $from = (new DateTime('-29 days', $tz))->format('Y-m-d');
        $q = $db->prepare('SELECT gun, COUNT(*) FROM gun WHERE gun >= ? GROUP BY gun');
        $q->execute([$from]);
        $daily = $q->fetchAll(PDO::FETCH_KEY_PAIR);
    } else $errors[] = 'Sayaç henüz hiç bildirim almadı (uygulamanın sayaçlı sürümü kurulunca dolar).';
} catch (Throwable $e) { $errors[] = 'Sayaç okunamadı.'; }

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
        $dl['releases'][] = ['tag' => $r['tag_name'], 'date' => $r['published_at'], 'setup' => $setup, 'update' => $upd];
    }
} else $errors[] = 'GitHub indirme sayıları alınamadı (bir saat sonra yeniden denenir).';

// --- Topluluk havuzu ---
// Gece çeviri iş akışı her çalışmada havuz-durum.json yazar: imleç (çevrilen yere kadar) ve birikimli sayılar.
// İmlecin gerisindeki satırlar işlenmiştir; "bekleyen" yalnız imleçten sonrakilerdir.
$pool = ['total' => 0, 'pending' => 0, 'games' => [], 'cursor' => 0, 'done' => 0, 'translated' => 0, 'ready' => 0,
         'dropped' => 0, 'last' => 0, 'run' => null];
$st = json_decode((string)cached_get('https://raw.githubusercontent.com/' . YAMA_REPO . '/main/havuz-durum.json', $veri . '/havuz-durum.json', 300), true);
if (is_array($st)) {
    $pool['cursor'] = (int)($st['imlec'] ?? 0);
    $pool['translated'] = (int)($st['cevrilen'] ?? 0);
    $pool['ready'] = (int)($st['hazir'] ?? 0);
    $pool['dropped'] = (int)($st['elenen'] ?? 0);
    $pool['done'] = $pool['translated'] + $pool['ready'];
    $pool['last'] = (int)($st['son_calisma'] ?? 0);
    $pool['run'] = is_array($st['son'] ?? null) ? $st['son'] : null;
} else {
    $cursor = cached_get('https://raw.githubusercontent.com/' . YAMA_REPO . '/main/havuz-imleci.txt', $veri . '/havuz-imleci.txt', 300);
    $pool['cursor'] = (int)trim((string)$cursor);
}
$gameStat = is_array($st['oyunlar'] ?? null) ? $st['oyunlar'] : [];
try {
    if ($db = open_db($veri . '/havuz.sqlite')) {
        $q = $db->prepare('SELECT oyun, COUNT(*), SUM(id > ?), SUM(sayi) FROM satir GROUP BY oyun ORDER BY COUNT(*) DESC');
        $q->execute([$pool['cursor']]);
        foreach ($q->fetchAll(PDO::FETCH_NUM) as [$g, $c, $p, $s]) {
            $gs = is_array($gameStat[$g] ?? null) ? $gameStat[$g] : [];
            $pool['games'][] = ['id' => $g, 'count' => (int)$c, 'pending' => (int)$p, 'seen' => (int)$s,
                                'done' => (int)($gs['cevrilen'] ?? 0) + (int)($gs['hazir'] ?? 0)];
            $pool['total'] += (int)$c; $pool['pending'] += (int)$p;
        }
    }
} catch (Throwable $e) { $errors[] = 'Havuz okunamadı.'; }

// --- Yamalar ---
$packs = [];
$kat = cached_get('https://github.com/' . YAMA_REPO . '/releases/download/yamalar/katalog.json', $veri . '/katalog.json', 3600);
$k = $kat ? json_decode($kat, true) : null;
if (is_array($k)) foreach ($k['yamalar'] ?? [] as $p) $packs[] = $p;

// Son 30 günün grafiği
$days = [];
for ($i = 29; $i >= 0; $i--) {
    $d = (new DateTime("-$i days", $tz))->format('Y-m-d');
    $days[$d] = (int)($daily[$d] ?? 0);
}
$maxDay = max(1, max($days));
$maxVer = max(1, $versions ? max($versions) : 1);
?>
<!DOCTYPE html>
<html lang="tr">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="robots" content="noindex, nofollow">
<title>Oyun Çevirmen · Yönetim</title>
<style>
  :root { --bg:#0b0d12; --card:#141821; --line:#232938; --text:#e8ebf2; --muted:#8a93a6; --acc:#2dd4bf; --acc2:#a78bfa; }
  * { box-sizing: border-box; }
  body { margin:0; background:var(--bg); color:var(--text); font:15px/1.5 "Segoe UI", system-ui, sans-serif; }
  main { max-width:1180px; margin:0 auto; padding:32px 20px 60px; }
  h1 { font-size:26px; margin:0 0 4px; }
  h2 { font-size:15px; text-transform:uppercase; letter-spacing:.06em; color:var(--muted); margin:34px 0 12px; }
  .sub { color:var(--muted); margin:0 0 8px; }
  .grid { display:grid; grid-template-columns:repeat(auto-fit,minmax(160px,1fr)); gap:12px; }
  .card { background:var(--card); border:1px solid var(--line); border-radius:14px; padding:16px 18px; }
  .big { font-size:30px; font-weight:700; line-height:1.1; }
  .lbl { color:var(--muted); font-size:13px; margin-top:4px; }
  .live { color:var(--acc); }
  .chart { display:flex; align-items:flex-end; gap:4px; height:150px; padding-top:10px; }
  .bar { flex:1; background:linear-gradient(var(--acc),#0f766e); border-radius:4px 4px 0 0; min-height:2px; position:relative; }
  .bar span { position:absolute; top:-18px; left:50%; transform:translateX(-50%); font-size:10px; color:var(--muted); }
  .axis { display:flex; justify-content:space-between; color:var(--muted); font-size:11px; margin-top:6px; }
  table { width:100%; border-collapse:collapse; }
  th, td { text-align:left; padding:8px 10px; border-bottom:1px solid var(--line); font-size:14px; }
  th { color:var(--muted); font-weight:600; font-size:12px; text-transform:uppercase; letter-spacing:.04em; }
  td.r, th.r { text-align:right; }
  .hbar { height:8px; background:var(--acc2); border-radius:4px; }
  .two { display:grid; grid-template-columns:1fr 1fr; gap:12px; }
  @media (max-width:800px) { .two { grid-template-columns:1fr; } }
  .warn { background:#2a1f0b; border:1px solid #5b4310; color:#fbbf24; border-radius:10px; padding:10px 14px; margin:12px 0; font-size:14px; }
  .note { color:var(--muted); font-size:12.5px; margin-top:8px; }
</style>
</head>
<body>
<main>
  <h1>Oyun Çevirmen · Yönetim</h1>
  <p class="sub"><?= h((new DateTime('now', $tz))->format('d.m.Y H:i')) ?> itibarıyla. Sayfayı yenileyince güncellenir.</p>
  <?php foreach ($errors as $e): ?><div class="warn"><?= h($e) ?></div><?php endforeach; ?>

  <h2>Kullanıcılar</h2>
  <div class="grid">
    <div class="card"><div class="big live"><?= n($u['online']) ?></div><div class="lbl">Şu an açık</div></div>
    <div class="card"><div class="big"><?= n($u['day']) ?></div><div class="lbl">Son 24 saat</div></div>
    <div class="card"><div class="big"><?= n($u['week']) ?></div><div class="lbl">Son 7 gün</div></div>
    <div class="card"><div class="big"><?= n($u['month']) ?></div><div class="lbl">Son 30 gün</div></div>
    <div class="card"><div class="big"><?= n($u['total']) ?></div><div class="lbl">Toplam kurulum</div></div>
    <div class="card"><div class="big"><?= n($u['new7']) ?></div><div class="lbl">Yeni kurulum · 7 gün (30 gün: <?= n($u['new30']) ?>)</div></div>
  </div>
  <p class="note">Yalnız sayaçlı sürümleri (1.0.10 ve sonrası) kullananlar sayılır; uygulamada "katılma" kapalı olanlar sayılmaz.</p>

  <h2>Günlük kullanıcı · son 30 gün</h2>
  <div class="card">
    <div class="chart">
      <?php foreach ($days as $d => $c): ?>
        <div class="bar" style="height:<?= max(1, round($c / $maxDay * 100)) ?>%" title="<?= h($d) ?>: <?= $c ?>"><?php if ($c > 0): ?><span><?= $c ?></span><?php endif; ?></div>
      <?php endforeach; ?>
    </div>
    <div class="axis"><span><?= h(substr(array_key_first($days), 5)) ?></span><span>bugün</span></div>
  </div>

  <div class="two">
    <div>
      <h2>Sürümler · son 30 gün</h2>
      <div class="card">
        <?php if (!$versions): ?><div class="lbl">Henüz veri yok.</div><?php endif; ?>
        <table>
          <?php foreach ($versions as $v => $c): ?>
            <tr><td style="width:90px"><?= h($v) ?></td><td><div class="hbar" style="width:<?= round($c / $maxVer * 100) ?>%"></div></td><td class="r" style="width:60px"><?= n($c) ?></td></tr>
          <?php endforeach; ?>
        </table>
      </div>
    </div>
    <div>
      <h2>İndirmeler · GitHub</h2>
      <div class="grid" style="grid-template-columns:1fr 1fr">
        <div class="card"><div class="big"><?= n($dl['setup']) ?></div><div class="lbl">Kurulum dosyası</div></div>
        <div class="card"><div class="big"><?= n($dl['update']) ?></div><div class="lbl">Otomatik güncelleme</div></div>
      </div>
      <div class="card" style="margin-top:12px">
        <table>
          <tr><th>Sürüm</th><th>Tarih</th><th class="r">Kurulum</th><th class="r">Güncelleme</th></tr>
          <?php foreach (array_slice($dl['releases'], 0, 8) as $r): ?>
            <tr><td><?= h($r['tag']) ?></td><td><?= h($r['date'] ? (new DateTime($r['date']))->setTimezone($tz)->format('d.m H:i') : '') ?></td><td class="r"><?= n($r['setup']) ?></td><td class="r"><?= n($r['update']) ?></td></tr>
          <?php endforeach; ?>
        </table>
        <p class="note">GitHub sayıları saatte bir yenilenir.</p>
      </div>
    </div>
  </div>

  <h2>Topluluk havuzu</h2>
  <div class="grid">
    <div class="card"><div class="big"><?= n($pool['total']) ?></div><div class="lbl">Toplanan satır</div></div>
    <div class="card"><div class="big"><?= n($pool['pending']) ?></div><div class="lbl">Çeviri bekleyen (her gece 03:07)</div></div>
    <div class="card"><div class="big live"><?= n($pool['done']) ?></div><div class="lbl">Çevirisi tamamlanan<br><?= n($pool['translated']) ?> Gemini çevirdi · <?= n($pool['ready']) ?> zaten yamadaydı</div></div>
    <div class="card"><div class="big"><?= n(count($packs)) ?></div><div class="lbl">Yayındaki yama</div></div>
  </div>
  <p class="note">
    <?php if ($pool['last']): ?>
      Son çeviri çalışması: <?= h((new DateTime('@' . $pool['last']))->setTimezone($tz)->format('d.m.Y H:i')) ?><?php if ($pool['run']): ?> · <?= n($pool['run']['satir'] ?? 0) ?> satır işlendi, <?= n($pool['run']['cevrilen'] ?? 0) ?> yeni çeviri<?php if (!empty($pool['run']['durdu'])): ?> · yarıda kaldı: <?= h($pool['run']['durdu']) ?> (kalanlar sonraki gece)<?php endif; ?><?php endif; ?>.
    <?php else: ?>
      Çeviri iş akışı henüz çalışmadı.
    <?php endif; ?>
    <?php if ($pool['dropped']): ?> Elenen (geçersiz oyun ya da kullanılamaz çeviri): <?= n($pool['dropped']) ?>.<?php endif; ?>
    Sayılar en geç 5 dakikada bir yenilenir.
  </p>
  <?php if ($pool['games']): ?>
  <div class="card" style="margin-top:12px">
    <table>
      <tr><th>Oyun</th><th class="r">Satır</th><th class="r">Bekleyen</th><th class="r">Tamamlanan</th><th class="r">Görülme</th></tr>
      <?php foreach ($pool['games'] as $g): ?>
        <tr><td><?= h($g['id']) ?></td><td class="r"><?= n($g['count']) ?></td><td class="r"><?= n($g['pending']) ?></td><td class="r"><?= n($g['done']) ?></td><td class="r"><?= n($g['seen']) ?></td></tr>
      <?php endforeach; ?>
    </table>
  </div>
  <?php endif; ?>

  <?php if ($packs): ?>
  <h2>Yamalar</h2>
  <div class="card">
    <table>
      <tr><th>Yama</th><th>Kimlik</th><th class="r">Boyut</th></tr>
      <?php foreach ($packs as $p): ?>
        <tr><td><?= h($p['baslik'] ?? '') ?></td><td><?= h($p['id'] ?? '') ?></td><td class="r"><?= h(number_format(((int)($p['boyut'] ?? 0)) / 1048576, 1, ',', '.')) ?> MB</td></tr>
      <?php endforeach; ?>
    </table>
  </div>
  <?php endif; ?>
</main>
</body>
</html>
