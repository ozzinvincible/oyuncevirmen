<?php
// Oyun Çevirmen — uygulamadaki öneri kutusu. Gelen öneriyi iletisim@oyuncevirmen.com adresine e-postayla iletir.
declare(strict_types=1);
header('Content-Type: application/json; charset=utf-8');
header('X-Robots-Tag: noindex');

const TO = 'iletisim@oyuncevirmen.com';
const FROM = 'oneri@oyuncevirmen.com';
const LIMIT_PER_HOUR = 5;

function reply(int $code, bool $ok, string $msg): void {
    http_response_code($code);
    echo json_encode(['success' => $ok, 'message' => $msg], JSON_UNESCAPED_UNICODE);
    exit;
}

if ($_SERVER['REQUEST_METHOD'] !== 'POST') reply(405, false, 'Yalnız POST.');

$raw = file_get_contents('php://input', false, null, 0, 20000);
$data = json_decode($raw ?: '', true);
if (!is_array($data)) $data = $_POST;

$clean = static fn($v, int $max): string =>
    mb_substr(trim(str_replace(["\r", "\0"], '', (string)($v ?? ''))), 0, $max);

$message = $clean($data['Öneri'] ?? $data['message'] ?? '', 4000);
$contact = $clean($data['İletişim'] ?? $data['contact'] ?? '', 200);
$version = $clean($data['Sürüm'] ?? $data['version'] ?? '', 60);
$honey   = $clean($data['_honey'] ?? '', 10);

if ($honey !== '') reply(200, true, 'Teşekkürler.');           // bot: sessizce yut
if (mb_strlen($message) < 3) reply(400, false, 'Öneri boş.');

// Basit sınır: aynı adresten saatte en fazla LIMIT_PER_HOUR öneri.
$ip = $_SERVER['REMOTE_ADDR'] ?? '0';
$dir = sys_get_temp_dir() . '/oyuncevirmen-oneri';
@mkdir($dir, 0700, true);
$file = $dir . '/' . hash('sha256', $ip . 'oc-tuz');
$now = time();
$hits = array_filter(array_map('intval', @file($file, FILE_IGNORE_NEW_LINES) ?: []), fn($t) => $t > $now - 3600);
if (count($hits) >= LIMIT_PER_HOUR) reply(429, false, 'Çok fazla öneri gönderildi, biraz sonra tekrar deneyin.');
$hits[] = $now;
@file_put_contents($file, implode("\n", $hits), LOCK_EX);

$body = "Yeni öneri\n\n" . $message . "\n\n"
      . "İletişim: " . ($contact !== '' ? $contact : '(yazılmadı)') . "\n"
      . "Sürüm: " . ($version !== '' ? $version : '?') . "\n"
      . "Tarih: " . date('d.m.Y H:i') . "\n";

$headers = [
    'From: Oyun Çevirmen <' . FROM . '>',
    'Content-Type: text/plain; charset=UTF-8',
    'Content-Transfer-Encoding: 8bit',
    'MIME-Version: 1.0',
];
// Kullanıcı geçerli bir e-posta yazdıysa "Yanıtla" doğrudan ona gitsin.
if (filter_var($contact, FILTER_VALIDATE_EMAIL)) $headers[] = 'Reply-To: ' . $contact;

$subject = '=?UTF-8?B?' . base64_encode('Oyun Çevirmen: yeni öneri') . '?=';
$ok = mail(TO, $subject, $body, implode("\r\n", $headers), '-f' . FROM);
$ok ? reply(200, true, 'Teşekkürler.') : reply(500, false, 'E-posta gönderilemedi.');
