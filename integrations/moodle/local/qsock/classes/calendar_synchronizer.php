<?php

namespace local_qsock;

defined('MOODLE_INTERNAL') || die();

final class calendar_synchronizer {
    public static function sync(int $courseid): void {
        global $CFG, $DB;
        require_once($CFG->dirroot . '/calendar/lib.php');

        $lock = \core\lock\lock_config::get_lock_factory('local_qsock_calendar')->get_lock((string) $courseid, 10);
        if (!$lock) {
            throw new \moodle_exception('synclocked', 'local_qsock');
        }
        try {
            $activities = get_coursemodules_in_course('qsock', $courseid) ?: [];
            $byinstance = array_column($activities, null, 'instance');
            $lessons = $activities ? self::validate(client::calendar($courseid)) : [];
            $previous = $DB->get_records('local_qsock_lessons', ['courseid' => $courseid]);
            $previous = array_column($previous, null, 'lessonid');
            $transaction = $DB->start_delegated_transaction();
            try {
                foreach ($lessons as $id => $lesson) {
                    $module = $byinstance[(int) $lesson['activityId']] ?? null;
                    if ($module === null) {
                        continue;
                    }
                    self::save($courseid, $lesson, $module, $previous[$id] ?? null);
                    unset($previous[$id]);
                }
                foreach ($previous as $mapping) {
                    if ((int) $mapping->timestart < time()) {
                        continue;
                    }
                    if ($event = self::event($mapping)) {
                        $event->delete();
                    }
                    $DB->delete_records('local_qsock_lessons', ['id' => $mapping->id]);
                }
                $transaction->allow_commit();
            } catch (\Throwable $error) {
                $transaction->rollback($error);
            }
        } finally {
            $lock->release();
        }
    }

    private static function save(int $courseid, array $lesson, object $module, ?object $mapping): void {
        global $DB;
        $url = new \moodle_url('/mod/qsock/view.php', ['id' => $module->id]);
        $record = (object) [
            'name' => clean_param($lesson['title'], PARAM_TEXT),
            'description' => \html_writer::link($url, get_string('openlessonevent', 'local_qsock')),
            'format' => FORMAT_HTML,
            'courseid' => $courseid,
            'groupid' => 0,
            'userid' => 0,
            'modulename' => '',
            'component' => 'local_qsock',
            'eventtype' => 'course',
            'timestart' => $lesson['startsAt'],
            'timeduration' => $lesson['duration'],
            'visible' => (int) $module->visible,
        ];
        $event = $mapping ? self::event($mapping) : null;
        if ($event) {
            foreach (['name', 'description', 'timestart', 'timeduration', 'visible'] as $field) {
                if ((string) $event->$field !== (string) $record->$field) {
                    if (!$event->update($record, false)) {
                        throw new \moodle_exception('calendarupdatefailed', 'local_qsock');
                    }
                    break;
                }
            }
        } else {
            $event = \calendar_event::create($record, false);
            if (!$event) {
                throw new \moodle_exception('calendarupdatefailed', 'local_qsock');
            }
        }
        if (!$mapping) {
            $DB->insert_record('local_qsock_lessons', (object) [
                'lessonid' => $lesson['id'], 'courseid' => $courseid,
                'eventid' => $event->id, 'timestart' => $record->timestart,
            ]);
        } else if ((int) $mapping->eventid !== (int) $event->id || (int) $mapping->timestart !== $record->timestart) {
            $mapping->eventid = $event->id;
            $mapping->timestart = $record->timestart;
            $DB->update_record('local_qsock_lessons', $mapping);
        }
    }

    private static function event(object $mapping): ?\calendar_event {
        global $DB;
        $record = $DB->get_record('event', [
            'id' => $mapping->eventid, 'courseid' => $mapping->courseid, 'component' => 'local_qsock',
        ]);
        return $record ? \calendar_event::load($record) : null;
    }

    private static function validate(array $payload): array {
        $lessons = [];
        foreach ($payload as $lesson) {
            if (!is_array($lesson) || !is_string($lesson['id'] ?? null)
                    || !preg_match('/\A[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}\z/i', $lesson['id'])
                    || isset($lessons[$lesson['id']]) || !is_string($lesson['title'] ?? null)
                    || !is_string($lesson['activityId'] ?? null) || !ctype_digit($lesson['activityId'])
                    || !is_int($lesson['startsAt'] ?? null) || $lesson['startsAt'] <= 0
                    || !is_int($lesson['duration'] ?? null) || $lesson['duration'] < 900 || $lesson['duration'] > 28800) {
                throw new \moodle_exception('invalidresponse', 'local_qsock');
            }
            $lessons[$lesson['id']] = $lesson;
        }
        return $lessons;
    }
}
