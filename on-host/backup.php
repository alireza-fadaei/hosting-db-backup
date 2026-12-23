<?php
declare(strict_types=1);

// Loads BACKUP_API_TOKEN, BACKUP_STORAGE_DIR, and optional MYSQLDUMP_BIN from .env beside this file.
// This endpoint must be served over HTTPS. Requires PHP 8+ and mysqldump.
const MAX_BODY = 65536;

function load_dotenv(): void {
    $path = __DIR__ . DIRECTORY_SEPARATOR . '.env';
    if (!is_file($path) || !is_readable($path)) return;
    foreach (file($path, FILE_IGNORE_NEW_LINES) ?: [] as $line) {
        $line = trim($line);
        if ($line === '' || str_starts_with($line, '#')) continue;
        $pos = strpos($line, '=');
        if ($pos === false) continue;
        $key = trim(substr($line, 0, $pos));
        $value = trim(substr($line, $pos + 1));
        if (!preg_match('/^[A-Z][A-Z0-9_]*$/', $key)) continue;
        if (strlen($value) >= 2 && (($value[0] === '"' && str_ends_with($value, '"')) || ($value[0] === "'" && str_ends_with($value, "'")))) {
            $value = substr($value, 1, -1);
        }
        putenv($key . '=' . $value);
        $_ENV[$key] = $value;
    }
}

load_dotenv();

function respond(int $status, array $data): never {
    http_response_code($status);
    header('Content-Type: application/json; charset=utf-8');
    header('Cache-Control: no-store');
    echo json_encode($data, JSON_UNESCAPED_SLASHES | JSON_UNESCAPED_UNICODE);
    exit;
}

function storage_dir(): string {
    $dir = getenv('BACKUP_STORAGE_DIR');
    if ($dir === false || trim($dir) === '') {
        respond(500, ['error' => 'storage_dir_unset', 'message' => 'BACKUP_STORAGE_DIR در فایل .env تنظیم نشده یا خالی است.']);
    }
    $dir = trim($dir);
    $absolute = str_starts_with($dir, DIRECTORY_SEPARATOR);
    if (DIRECTORY_SEPARATOR === '\\') {
        $absolute = $absolute || (bool)preg_match('/^[A-Za-z]:[\\\\\/]/', $dir) || str_starts_with($dir, '\\\\');
    }
    if (!$absolute) {
        respond(500, ['error' => 'storage_dir_not_absolute', 'message' => 'مقدار BACKUP_STORAGE_DIR باید مسیر مطلق باشد.']);
    }
    if (file_exists($dir) && !is_dir($dir)) {
        respond(500, ['error' => 'storage_path_not_directory', 'message' => 'مسیر BACKUP_STORAGE_DIR به یک فایل اشاره می‌کند؛ یک پوشهٔ خصوصی انتخاب کنید.']);
    }
    if (!is_dir($dir)) {
        respond(500, ['error' => 'storage_dir_not_found', 'message' => 'پوشهٔ BACKUP_STORAGE_DIR وجود ندارد؛ پوشه را روی هاست بسازید و مسیر را بررسی کنید.']);
    }
    $resolved = realpath($dir);
    if ($resolved === false) {
        respond(500, ['error' => 'storage_dir_unresolvable', 'message' => 'مسیر BACKUP_STORAGE_DIR قابل‌خواندن یا قابل‌حل نیست؛ مسیر و دسترسی‌های پوشه را بررسی کنید.']);
    }
    $probe = $resolved . DIRECTORY_SEPARATOR . '.backup-write-' . bin2hex(random_bytes(8));
    $handle = @fopen($probe, 'x');
    if ($handle === false) {
        respond(500, ['error' => 'storage_dir_not_writable', 'message' => 'کاربر اجرای PHP اجازهٔ نوشتن در پوشهٔ BACKUP_STORAGE_DIR را ندارد.']);
    }
    fclose($handle);
    if (!@unlink($probe)) {
        respond(500, ['error' => 'storage_dir_cleanup_failed', 'message' => 'PHP توانست در پوشهٔ ذخیره‌سازی بنویسد، اما فایل آزمایشی را پاک نکرد؛ دسترسی حذف فایل را بررسی کنید.']);
    }
    if ($resolved === DIRECTORY_SEPARATOR) return $resolved;
    return rtrim($resolved, DIRECTORY_SEPARATOR);
}

function auth(): void {
    $expected = getenv('BACKUP_API_TOKEN');
    $header = $_SERVER['HTTP_AUTHORIZATION'] ?? '';
    if (!$expected || !preg_match('/^Bearer\s+(.+)$/i', $header, $m) || !hash_equals($expected, trim($m[1]))) {
        respond(401, ['error' => 'unauthorized']);
    }
}

function input_json(): array {
    $raw = file_get_contents('php://input', false, null, 0, MAX_BODY + 1);
    if ($raw === false || strlen($raw) > MAX_BODY) respond(413, ['error' => 'request_too_large']);
    $data = json_decode($raw, true);
    if (!is_array($data)) respond(400, ['error' => 'invalid_json']);
    return $data;
}

function jalali_date(int $gy, int $gm, int $gd): array {
    $gdm = [0,31,59,90,120,151,181,212,243,273,304,334];
    $gy2 = ($gm > 2) ? $gy + 1 : $gy;
    $days = 355666 + 365 * $gy + intdiv($gy2 + 3, 4) - intdiv($gy2 + 99, 100) + intdiv($gy2 + 399, 400) + $gd + $gdm[$gm - 1];
    $jy = -1595 + 33 * intdiv($days, 12053); $days %= 12053;
    $jy += 4 * intdiv($days, 1461); $days %= 1461;
    if ($days > 365) { $jy += intdiv($days - 1, 365); $days = ($days - 1) % 365; }
    if ($days < 186) return [$jy, 1 + intdiv($days, 31), 1 + $days % 31];
    $days -= 186; return [$jy, 7 + intdiv($days, 30), 1 + $days % 30];
}

function valid_id(string $id): bool { return (bool)preg_match('/^[a-f0-9]{48}$/', $id); }
function meta_path(string $dir, string $id): string { return $dir . DIRECTORY_SEPARATOR . $id . '.json'; }
function artifact_path(string $dir, array $meta): string { return $dir . DIRECTORY_SEPARATOR . $meta['file']; }

auth();
$dir = storage_dir();
$method = $_SERVER['REQUEST_METHOD'] ?? 'GET';
$action = $_GET['action'] ?? '';

if ($method === 'POST' && $action === 'prepare') {
    $in = input_json();
    foreach (['database', 'username', 'password'] as $key) {
        if (!isset($in[$key]) || !is_string($in[$key]) || $in[$key] === '') respond(400, ['error' => 'missing_' . $key]);
    }
    $db = $in['database']; $user = $in['username']; $pass = $in['password'];
    if (strlen($db) > 64 || strlen($user) > 128 || strlen($pass) > 1024 || str_contains($db, "\0")) respond(400, ['error' => 'invalid_credentials']);
    $host = isset($in['host']) && is_string($in['host']) ? $in['host'] : 'localhost';
    if (strlen($host) > 255 || str_contains($host, "\0")) respond(400, ['error' => 'invalid_host']);

    $id = bin2hex(random_bytes(24));
    $cnf = tempnam($dir, '.cnf-');
    if ($cnf === false) respond(500, ['error' => 'temporary_file_failed']);
    chmod($cnf, 0600);
    $escape = static fn(string $s): string => '"' . str_replace(['\\', '"', "\n", "\r"], ['\\\\', '\\"', '\\n', '\\r'], $s) . '"';
    $contents = "[client]\nhost=" . $escape($host) . "\nuser=" . $escape($user) . "\npassword=" . $escape($pass) . "\n";
    if (file_put_contents($cnf, $contents, LOCK_EX) === false) { @unlink($cnf); respond(500, ['error' => 'temporary_file_failed']); }

    $dump = getenv('MYSQLDUMP_BIN') ?: 'mysqldump';
    $plain = $dir . DIRECTORY_SEPARATOR . '.' . $id . '.sql';
    $gzip = $dir . DIRECTORY_SEPARATOR . $id . '.sql.gz';
    $cmd = [$dump, '--defaults-extra-file=' . $cnf, '--single-transaction', '--quick', '--routines', '--triggers', '--events', '--hex-blob', '--default-character-set=utf8mb4', '--', $db];
    $pipes = []; $proc = @proc_open($cmd, [0 => ['pipe','r'], 1 => ['file', $plain, 'wb'], 2 => ['pipe','w']], $pipes, null, null, ['bypass_shell' => true]);
    if (!is_resource($proc)) { @unlink($cnf); @unlink($plain); respond(500, ['error' => 'mysqldump_unavailable']); }
    fclose($pipes[0]); $err = stream_get_contents($pipes[2], 4096); fclose($pipes[2]); $code = proc_close($proc); @unlink($cnf);
    if ($code !== 0 || !is_file($plain) || filesize($plain) === 0) { @unlink($plain); respond(500, ['error' => 'dump_failed', 'detail' => 'Database dump command failed']); }
    $gz = @gzopen($gzip, 'wb9'); $src = @fopen($plain, 'rb');
    if (!$gz || !$src) { if ($gz) gzclose($gz); if ($src) fclose($src); @unlink($plain); @unlink($gzip); respond(500, ['error' => 'compression_failed']); }
    while (!feof($src)) { $chunk = fread($src, 1048576); if ($chunk === false || gzwrite($gz, $chunk) === false) { fclose($src); gzclose($gz); @unlink($plain); @unlink($gzip); respond(500, ['error' => 'compression_failed']); } }
    fclose($src); gzclose($gz); @unlink($plain);
    $hash = hash_file('sha256', $gzip); $size = filesize($gzip);
    $now = getdate(); [$jy, $jm, $jd] = jalali_date($now['year'], $now['mon'], $now['mday']);
    $safeDb = preg_replace('/[^A-Za-z0-9_.-]+/', '_', $db) ?: 'database';
    $filename = sprintf('%s-%04d%02d%02d-%02d%02d%02d.sql.gz', $safeDb, $jy, $jm, $jd, $now['hours'], $now['minutes'], $now['seconds']);
    $meta = ['file' => $id . '.sql.gz', 'name' => $filename, 'sha256' => $hash, 'size' => $size, 'created' => time()];
    if (file_put_contents(meta_path($dir, $id), json_encode($meta), LOCK_EX) === false) { @unlink($gzip); respond(500, ['error' => 'metadata_failed']); }
    respond(200, ['id' => $id, 'filename' => $filename, 'sha256' => $hash, 'size' => $size]);
}

if ($method === 'GET' && $action === 'download') {
    $id = (string)($_GET['id'] ?? ''); if (!valid_id($id)) respond(400, ['error' => 'invalid_id']);
    $mp = meta_path($dir, $id); $meta = is_file($mp) ? json_decode((string)file_get_contents($mp), true) : null;
    if (!is_array($meta) || time() - (int)$meta['created'] > 86400 || !is_file(artifact_path($dir, $meta))) respond(404, ['error' => 'not_found']);
    header('Content-Type: application/gzip'); header('Content-Length: ' . (int)$meta['size']); header('X-Content-SHA256: ' . $meta['sha256']); header('Content-Disposition: attachment; filename="' . basename($meta['name']) . '"'); header('Cache-Control: no-store');
    readfile(artifact_path($dir, $meta)); exit;
}

if ($method === 'POST' && $action === 'delete') {
    $in = input_json(); $id = (string)($in['id'] ?? ''); $hash = (string)($in['sha256'] ?? '');
    if (!valid_id($id) || !preg_match('/^[a-f0-9]{64}$/', $hash)) respond(400, ['error' => 'invalid_request']);
    $mp = meta_path($dir, $id); $meta = is_file($mp) ? json_decode((string)file_get_contents($mp), true) : null;
    if (!is_array($meta)) respond(404, ['error' => 'not_found']);
    if (!hash_equals((string)$meta['sha256'], $hash)) respond(409, ['error' => 'hash_mismatch']);
    @unlink(artifact_path($dir, $meta)); @unlink($mp); respond(200, ['deleted' => true]);
}

respond(404, ['error' => 'unknown_action']);
