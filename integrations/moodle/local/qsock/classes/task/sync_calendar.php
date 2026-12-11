<?php

namespace local_qsock\task;

defined('MOODLE_INTERNAL') || die();

final class sync_calendar extends \core\task\scheduled_task {
    public function get_name(): string {
        return get_string('calendartask', 'local_qsock');
    }

    public function execute(): void {
        global $DB;

        if (!\local_qsock\client::is_configured() || !$DB->get_manager()->table_exists('qsock')) {
            return;
        }
        $courses = $DB->get_records_sql(
            "SELECT course AS id FROM {qsock} WHERE course <> :siteid
             UNION
             SELECT courseid AS id FROM {local_qsock_lessons} WHERE timestart >= :now",
            ['siteid' => SITEID, 'now' => time()]
        );
        $failed = 0;
        foreach (array_keys($courses) as $courseid) {
            try {
                \local_qsock\calendar_synchronizer::sync((int) $courseid);
            } catch (\moodle_exception $exception) {
                mtrace(get_string('synccoursefailed', 'local_qsock', (int) $courseid));
                $failed++;
            }
        }
        if ($failed > 0) {
            throw new \moodle_exception('syncfailed', 'local_qsock', '', $failed);
        }
    }
}
