<?php

namespace local_qsock\task;

defined('MOODLE_INTERNAL') || die();

final class sync_courses extends \core\task\scheduled_task {
    public function get_name(): string {
        return get_string('synctask', 'local_qsock');
    }

    public function execute(): void {
        global $DB;

        if (!\local_qsock\client::is_configured() || !$DB->get_manager()->table_exists('qsock')) {
            return;
        }

        $failed = 0;
        $courses = \local_qsock\synchronizer::managed_courses();
        try {
            foreach ($courses as $course) {
                try {
                    \local_qsock\synchronizer::sync((int)$course->course);
                } catch (\moodle_exception $exception) {
                    mtrace(get_string('synccoursefailed', 'local_qsock', (int)$course->course));
                    $failed++;
                }
            }
        } finally {
            $courses->close();
        }

        if ($failed > 0) {
            throw new \moodle_exception('syncfailed', 'local_qsock', '', $failed);
        }
    }
}
