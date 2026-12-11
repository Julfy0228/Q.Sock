<?php

namespace local_qsock;

defined('MOODLE_INTERNAL') || die();

final class observer {
    public static function course_changed(\core\event\base $event): void {
        global $DB;

        $courseid = (int)$event->courseid;
        if ($courseid <= 0 || $courseid === SITEID || !client::is_configured()) {
            return;
        }
        if (!$DB->get_manager()->table_exists('qsock')) {
            return;
        }
        if (!$DB->record_exists('qsock', ['course' => $courseid])
                && !$DB->record_exists('local_qsock_courses', ['courseid' => $courseid])) {
            return;
        }

        $task = new task\sync_course();
        $task->set_custom_data(['courseid' => $courseid]);
        \core\task\manager::queue_adhoc_task($task, true);
    }

    public static function module_changed(\core\event\base $event): void {
        if (($event->other['modulename'] ?? '') === 'qsock') {
            self::course_changed($event);
        }
    }
}
