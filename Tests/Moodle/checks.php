<?php
declare(strict_types=1);

define('MOODLE_INTERNAL', true);
define('FEATURE_MOD_INTRO', 'intro');
define('FEATURE_SHOW_DESCRIPTION', 'description');
define('FEATURE_BACKUP_MOODLE2', 'backup');
define('FEATURE_MOD_ARCHETYPE', 'archetype');
define('FEATURE_GRADE_HAS_GRADE', 'grade');
define('FEATURE_GROUPS', 'groups');
define('MOD_ARCHETYPE_RESOURCE', 'resource');

require_once __DIR__ . '/../../integrations/moodle/local/qsock/classes/client.php';
require_once __DIR__ . '/../../integrations/moodle/local/qsock/classes/synchronizer.php';
require_once __DIR__ . '/../../integrations/moodle/mod/qsock/lib.php';

use local_qsock\client;
use local_qsock\synchronizer;

final class moodle_exception extends RuntimeException {
    public function __construct(public readonly string $errorcode, string $component) {
        parent::__construct($component . '/' . $errorcode);
    }
}

final class fixture_database {
    public array $tables = ['local_qsock_users' => [], 'qsock' => []];
    private int $nextid = 1;

    public function get_record(string $table, array $values): object|false {
        foreach ($this->tables[$table] as $record) {
            foreach ($values as $key => $value) {
                if ($record->$key !== $value) {
                    continue 2;
                }
            }
            return clone $record;
        }
        return false;
    }

    public function insert_record(string $table, object $record): int {
        $copy = clone $record;
        $copy->id = $this->nextid++;
        $this->tables[$table][$copy->id] = $copy;
        return $copy->id;
    }

    public function update_record(string $table, object $record): bool {
        $saved = $this->tables[$table][$record->id];
        $this->tables[$table][$record->id] = (object)array_replace((array)$saved, (array)$record);
        return true;
    }

    public function delete_records(string $table, array $values): void {
        unset($this->tables[$table][$values['id']]);
    }

    public function record_exists_sql(string $sql, array $parameters): bool {
        return $parameters === [7, 'student'];
    }
}

function get_config(string $component, string $name): mixed {
    return $GLOBALS['fixtureconfig'][$component][$name] ?? false;
}

function fullname(object $user): string {
    return $user->firstname . ' ' . $user->lastname;
}

function is_siteadmin(object $user): bool {
    return $user->id === 1;
}

function check(bool $condition, string $failure): void {
    if (!$condition) {
        throw new RuntimeException($failure);
    }
}

function expect_invalid_subject(object $user): void {
    try {
        client::subject($user);
    } catch (moodle_exception $error) {
        check($error->errorcode === 'invalidsubject', 'Unexpected subject error');
        return;
    }
    throw new RuntimeException('Invalid subject accepted');
}

$DB = new fixture_database();
$fixtureconfig = [];
$user = (object)[
    'id' => 7, 'username' => 'student', 'idnumber' => 'UNI-42', 'firstname' => 'Test',
    'lastname' => 'Student', 'deleted' => 0, 'suspended' => 0,
];

check(client::subject($user) === 'student', 'Default subject must use username');
$fixtureconfig['local_qsock']['subjectfield'] = 'idnumber';
check(client::subject($user) === 'UNI-42', 'Configured subject field ignored');
expect_invalid_subject((object)[]);
expect_invalid_subject((object)['idnumber' => str_repeat('a', 101)]);
echo "PASS: Moodle identity selection and validation.\n";
$launchurl = 'https://messenger.example/avalonia/index.html#launch=' . str_repeat('a', 64);
check(client::launch_location($launchurl, 'Chrome/140.0') === $launchurl, 'Desktop must retain the browser URL');
$intent = client::launch_location($launchurl, 'Android 10 Chrome/140.0');
check(str_starts_with($intent, 'intent://launch?code=' . str_repeat('a', 64)), 'Android launch URI missing');
check(str_contains($intent, 'S.browser_fallback_url=' . rawurlencode($launchurl)), 'Android browser fallback missing');
echo "PASS: Moodle Android app and browser fallback links.\n";

$payload = synchronizer::user($user);
check($payload['subject'] === 'UNI-42' && $payload['displayName'] === 'Test Student'
    && $payload['isStudent'] && !$payload['isAdmin'] && !$payload['suspended'], 'Incorrect Moodle student mapping');
$user->idnumber = 'UNI-43';
check(synchronizer::user($user)['subject'] === 'UNI-43', 'Active identity did not update');
$user->deleted = 1;
$user->idnumber = '';
$payload = synchronizer::user($user);
check($payload['subject'] === 'UNI-43' && $payload['suspended'], 'Deleted user must retain the last identity and be disabled');
echo "PASS: Moodle synchronization and deleted identity mapping.\n";

check(qsock_supports(FEATURE_MOD_INTRO) === true && qsock_supports(FEATURE_BACKUP_MOODLE2) === true
    && qsock_supports(FEATURE_GRADE_HAS_GRADE) === false && qsock_supports('unknown') === null,
    'Unexpected activity features');
$id = qsock_add_instance((object)['course' => 42, 'name' => 'Entry']);
$entry = $DB->get_record('qsock', ['id' => $id]);
check($entry && $entry->course === 42 && $entry->timecreated > 0, 'Activity not saved');
check(qsock_update_instance((object)['instance' => $id, 'name' => 'Renamed']), 'Could not update activity');
$entry = $DB->get_record('qsock', ['id' => $id]);
check($entry && $entry->name === 'Renamed' && $entry->timemodified >= $entry->timecreated, 'Activity update lost');
check(qsock_delete_instance($id) && !$DB->get_record('qsock', ['id' => $id]), 'Activity not deleted');
echo "PASS: Moodle activity lifecycle.\n";
