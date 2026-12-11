<?php

namespace local_qsock\task;

defined('MOODLE_INTERNAL') || die();

final class sync_course extends \core\task\adhoc_task {
    public function execute(): void {
        if (\local_qsock\client::is_configured()) {
            \local_qsock\synchronizer::sync((int)$this->get_custom_data()->courseid);
        }
    }
}
