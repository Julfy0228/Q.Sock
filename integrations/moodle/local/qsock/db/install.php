<?php

defined('MOODLE_INTERNAL') || die();

function xmldb_local_qsock_install(): void {
    set_config('siteid', bin2hex(random_bytes(16)), 'local_qsock');
}
