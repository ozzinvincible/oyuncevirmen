<?php
// Oyun Çevirmen — yönetim paneli: şu an açık kurulumlar (panel her 15 saniyede bir sorar).
declare(strict_types=1);
require __DIR__ . '/_veri.php';
header('Content-Type: application/json; charset=utf-8');
header('X-Robots-Tag: noindex, nofollow');
header('Cache-Control: no-store');
try {
    echo json_encode(live_data(), JSON_UNESCAPED_UNICODE);
} catch (Throwable $e) {
    http_response_code(500);
    echo json_encode(['error' => 'okunamadı']);
}
