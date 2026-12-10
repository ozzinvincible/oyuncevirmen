<?php
// Oyun Çevirmen — yönetim paneli: veriyi toplar, panel.html şablonuna gömer (görünüm ve animasyonlar şablonda).
// Bu klasör cPanel "Dizin Gizliliği" ile şifrelenir; şifresiz açılmamalı.
declare(strict_types=1);
require __DIR__ . '/_veri.php';

$nonce = base64_encode(random_bytes(16));
header('Content-Type: text/html; charset=utf-8');
header('X-Robots-Tag: noindex, nofollow');
header('Cache-Control: no-store');
header("Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; script-src 'nonce-$nonce'; connect-src 'self'; img-src data:");

try { $data = panel_data(); }
catch (Throwable $e) { $data = ['errors' => ['Panel verisi okunamadı.']]; }

// JSON </script> ile bitemez: < ve > kaçışlı.
$json = json_encode($data, JSON_UNESCAPED_UNICODE | JSON_HEX_TAG | JSON_HEX_AMP | JSON_HEX_APOS | JSON_HEX_QUOT);
echo str_replace(['{{NONCE}}', '{{VERI}}'], [$nonce, $json], (string)file_get_contents(__DIR__ . '/panel.html'));
