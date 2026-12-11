<?php

defined('MOODLE_INTERNAL') || die();
require_once(__DIR__ . '/backup_qsock_stepslib.php');

class backup_qsock_activity_task extends backup_activity_task {
    protected function define_my_settings(): void {}

    protected function define_my_steps(): void {
        $this->add_step(new backup_qsock_activity_structure_step('qsock_structure', 'qsock.xml'));
    }

    public static function encode_content_links($content): string {
        global $CFG;

        $site = preg_quote($CFG->wwwroot, '~');
        return preg_replace([
            '~' . $site . '/mod/qsock/index\.php\?id=(\d+)~',
            '~' . $site . '/mod/qsock/view\.php\?id=(\d+)~',
        ], ['$$@QSOCKINDEX*$1@$$', '$$@QSOCKVIEWBYID*$1@$$'], $content);
    }
}
