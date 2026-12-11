<?php

namespace local_qsock;

defined('MOODLE_INTERNAL') || die();

final class client {
    private const API_PATH = '/api/modules/moodle/';

    public static function is_configured(): bool {
        return self::configuration() !== null;
    }

    public static function sync(int $courseid, string $name, array $members, array $groups = []): void {
        self::request('sync', [
            'courseId' => (string)$courseid,
            'name' => $name,
            'members' => $members,
            'groups' => $groups,
        ], 204);
    }

    public static function calendar(int $courseid): array {
        $response = self::request('calendar', ['courseId' => (string)$courseid], 200);
        $events = json_decode($response, true);
        if (!is_array($events) || !array_is_list($events)) {
            throw new \moodle_exception('invalidresponse', 'local_qsock');
        }
        return $events;
    }

    public static function launch(int $courseid, int $userid, int $activityid, string $activityname): string {
        $config = self::configuration();
        if ($config === null) {
            throw new \moodle_exception('notconfigured', 'local_qsock');
        }

        $response = self::request('launch', [
            'courseId' => (string)$courseid,
            'userId' => (string)$userid,
            'activityId' => (string)$activityid,
            'activityName' => $activityname,
        ], 200);
        $data = json_decode($response, true);
        $url = $data['url'] ?? null;
        if (!is_string($url) || !preg_match('~\A/api/modules/moodle/web/launch\?code=[a-zA-Z0-9_-]{43}\z~', $url)) {
            throw new \moodle_exception('invalidresponse', 'local_qsock');
        }

        return $config['publicurl'] . $url;
    }

    private static function request(string $route, array $data, int $expectedstatus): string {
        global $CFG;
        require_once($CFG->libdir . '/filelib.php');

        $config = self::configuration();
        if ($config === null) {
            throw new \moodle_exception('notconfigured', 'local_qsock');
        }

        $data['siteId'] = $config['siteid'];
        $body = json_encode($data, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES | JSON_THROW_ON_ERROR);
        $timestamp = (string)time();
        $nonce = bin2hex(random_bytes(16));
        $path = self::API_PATH . $route;
        $signature = hash_hmac('sha256', "$timestamp\n$nonce\n$path\n$body", $config['secret']);

        $curl = new \curl();
        $curl->setHeader([
            'Content-Type: application/json',
            'Accept: application/json',
            'X-QSock-Timestamp: ' . $timestamp,
            'X-QSock-Nonce: ' . $nonce,
            'X-QSock-Signature: ' . $signature,
        ]);
        $response = $curl->post($config['internalurl'] . $path, $body, [
            'CURLOPT_CONNECTTIMEOUT' => 5,
            'CURLOPT_TIMEOUT' => 20,
            'CURLOPT_FOLLOWLOCATION' => false,
            'CURLOPT_SSL_VERIFYPEER' => true,
            'CURLOPT_SSL_VERIFYHOST' => 2,
        ]);
        $status = (int)($curl->get_info()['http_code'] ?? 0);
        if ($status !== $expectedstatus || !is_string($response)) {
            throw new \moodle_exception('servererror', 'local_qsock', '', $status);
        }

        return $response;
    }

    private static function configuration(): ?array {
        $config = get_config('local_qsock');
        $siteid = trim($config->siteid ?? '');
        $secret = $config->secret ?? '';
        $publicurl = self::https_origin($config->serverurl ?? '');
        $internal = trim($config->serverinternalurl ?? '');
        $internalurl = $internal === '' ? $publicurl : self::https_origin($internal);
        if ($publicurl === null || $internalurl === null || strlen($secret) < 32
                || !preg_match('/\A[a-z0-9][a-z0-9-]{0,63}\z/', $siteid)) {
            return null;
        }

        return [
            'siteid' => $siteid,
            'secret' => $secret,
            'publicurl' => $publicurl,
            'internalurl' => $internalurl,
        ];
    }

    private static function https_origin(string $value): ?string {
        $url = trim($value);
        $parts = parse_url($url);
        if (filter_var($url, FILTER_VALIDATE_URL) === false
                || ($parts['scheme'] ?? '') !== 'https'
                || ($parts['host'] ?? '') === ''
                || !in_array($parts['path'] ?? '', ['', '/'], true)
                || isset($parts['user']) || isset($parts['pass'])
                || isset($parts['query']) || isset($parts['fragment'])) {
            return null;
        }

        return rtrim($url, '/');
    }
}
