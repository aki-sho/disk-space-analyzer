<?php
declare(strict_types=1);

use PHPMailer\PHPMailer\PHPMailer;

ini_set('display_errors', '0');
ini_set('zend.exception_ignore_args', '1');
header('Cache-Control: no-store');
header('X-Content-Type-Options: nosniff');
header('X-Disk-Space-Analyzer-Feedback: 1');

const MAX_REQUEST_BYTES = 32768;
const PER_IP_WINDOW = 600;
const GLOBAL_WINDOW = 3600;
const DUPLICATE_WINDOW = 180;
const DEFAULT_SOFTWARE_NAME = 'Disk Space Analyzer';
const DEFAULT_CATEGORY = '未分類';

if (!in_array(strtolower($_SERVER['HTTPS'] ?? ''), ['on', '1'], true)) {
    respond(400);
}
if (($_SERVER['REQUEST_METHOD'] ?? '') !== 'POST') {
    header('Allow: POST');
    respond(405);
}
$mediaType = strtolower(trim(explode(';', $_SERVER['CONTENT_TYPE'] ?? '', 2)[0]));
if ($mediaType !== 'application/json') {
    respond(415);
}
if ((int) ($_SERVER['CONTENT_LENGTH'] ?? 0) > MAX_REQUEST_BYTES) {
    respond(413);
}
$body = file_get_contents('php://input', false, null, 0, MAX_REQUEST_BYTES + 1);
if ($body === false) {
    respond(400);
}
if (strlen($body) > MAX_REQUEST_BYTES) {
    respond(413);
}
try {
    $report = json_decode($body, true, 8, JSON_THROW_ON_ERROR);
} catch (JsonException) {
    respond(400);
}
if (!is_array($report) || !in_array($report['type'] ?? null, ['bug', 'feedback'], true)
    || !isSingleLine($report['version'] ?? null, 80) || !isSingleLine($report['environment'] ?? null, 256)
    || !is_string($report['message'] ?? null)) {
    respond(400);
}
foreach (['softwareName' => DEFAULT_SOFTWARE_NAME, 'category' => DEFAULT_CATEGORY] as $field => $fallback) {
    $value = array_key_exists($field, $report) ? $report[$field] : $fallback;
    if (!isSingleLine($value, 80)) {
        respond(400);
    }
    $report[$field] = trim($value);
}
$message = trim($report['message']);
if (preg_match('/[^\p{Z}\s]/u', $message) !== 1 || str_contains($message, "\0") || utf16Length($message) > 4000) {
    respond(400);
}

umask(0077);
$private = dirname(__DIR__, 2) . '/disk-space-analyzer-feedback';
$address = filter_var($_SERVER['REMOTE_ADDR'] ?? '', FILTER_VALIDATE_IP) ?: 'unknown';
$client = hash('sha256', $address);
$fingerprintFields = [$report['type'], $report['version'], $report['environment'], $message];
if ($report['softwareName'] !== DEFAULT_SOFTWARE_NAME || $report['category'] !== DEFAULT_CATEGORY) {
    $fingerprintFields[] = $report['softwareName'];
    $fingerprintFields[] = $report['category'];
}
$fingerprint = hash('sha256', implode("\0", $fingerprintFields));
try {
    if (!is_readable($private . '/smtp.json') || !is_readable($private . '/vendor/autoload.php')) {
        respond(503);
    }
    $retryAfter = reserveSend($private, $client, $fingerprint, time());
    if ($retryAfter > 0) {
        header('Retry-After: ' . $retryAfter);
        respond(429);
    }
    sendReport($private, $report, $message);
    respond(204);
} catch (Throwable) {
    // SMTP diagnostics may contain envelope addresses. Use a fixed log message.
    error_log('Feedback email delivery could not be confirmed.');
    respond(503);
}

function respond(int $status): never
{
    http_response_code($status);
    exit;
}

function utf16Length(string $text): int
{
    return intdiv(strlen(mb_convert_encoding($text, 'UTF-16LE', 'UTF-8')), 2);
}

function isSingleLine(mixed $value, int $maximum): bool
{
    return is_string($value) && preg_match('/[^\p{Z}\s]/u', $value) === 1
        && preg_match('/[\p{Cc}\p{Zl}\p{Zp}]/u', $value) === 0 && utf16Length($value) <= $maximum;
}

function reserveSend(string $directory, string $client, string $fingerprint, int $now): int
{
    $lock = fopen($directory . '/rate.lock', 'c');
    if ($lock === false) {
        throw new RuntimeException('Rate limit lock unavailable.');
    }
    try {
        if (!flock($lock, LOCK_EX | LOCK_NB)) {
            throw new RuntimeException('Rate limit lock unavailable.');
        }
        $path = $directory . '/rate.json';
        $attempts = is_file($path) ? json_decode(file_get_contents($path), true, 8, JSON_THROW_ON_ERROR) : [];
        $attempts = array_values(array_filter($attempts, static fn(array $entry): bool => $entry[2] > $now - GLOBAL_WINDOW));
        if (count($attempts) >= 30) {
            return min(array_column($attempts, 2)) + GLOBAL_WINDOW - $now;
        }
        $recent = [];
        foreach ($attempts as [$previousClient, $previousFingerprint, $sentAt]) {
            if ($previousClient !== $client || $sentAt <= $now - PER_IP_WINDOW) {
                continue;
            }
            if ($previousFingerprint === $fingerprint && $sentAt > $now - DUPLICATE_WINDOW) {
                return $sentAt + DUPLICATE_WINDOW - $now;
            }
            $recent[] = $sentAt;
        }
        if (count($recent) >= 4) {
            return min($recent) + PER_IP_WINDOW - $now;
        }
        $attempts[] = [$client, $fingerprint, $now];
        $pending = tempnam($directory, 'rate-');
        if ($pending === false) {
            throw new RuntimeException('Rate limit state unavailable.');
        }
        try {
            $json = json_encode($attempts, JSON_THROW_ON_ERROR);
            if (file_put_contents($pending, $json) !== strlen($json) || !rename($pending, $path)) {
                throw new RuntimeException('Rate limit state unavailable.');
            }
        } finally {
            if (is_file($pending)) {
                unlink($pending);
            }
        }
        return 0;
    } finally {
        fclose($lock);
    }
}

function sendReport(string $private, array $report, string $message): void
{
    require_once $private . '/vendor/autoload.php';
    $settings = json_decode(file_get_contents($private . '/smtp.json'), true, 8, JSON_THROW_ON_ERROR);
    $reportType = $report['type'] === 'bug' ? '不具合報告' : 'ご意見・ご要望';
    $receivedAt = new DateTimeImmutable('now', new DateTimeZone('Asia/Tokyo'));

    $mail = new PHPMailer(true);
    $mail->isSMTP();
    $mail->Host = 'smtp.gmail.com';
    $mail->Port = 587;
    $mail->SMTPSecure = PHPMailer::ENCRYPTION_STARTTLS;
    $mail->SMTPAuth = true;
    $mail->Username = $settings['username'];
    $mail->Password = $settings['password'];
    $mail->Timeout = 8;
    $mail->getSMTPInstance()->Timelimit = 10;
    $mail->CharSet = PHPMailer::CHARSET_UTF8;
    $mail->Encoding = PHPMailer::ENCODING_BASE64;
    $mail->setFrom($settings['sender']);
    $mail->addAddress($settings['recipient']);
    $mail->Subject = '【' . $reportType . '】' . $report['softwareName'];
    $mail->Body = '送信日時  ' . $receivedAt->format('Y-m-d H:i:s P') . "\n"
        . 'ソフトウェア名  ' . $report['softwareName'] . "\n"
        . '分類  ' . $report['category'] . "\n"
        . 'バージョン  ' . $report['version'] . "\n"
        . '利用環境  ' . $report['environment'] . "\n\n" . $message;
    $mail->send();
}
