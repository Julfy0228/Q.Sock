<?php

namespace local_qsock\privacy;

defined('MOODLE_INTERNAL') || die();

final class provider implements \core_privacy\local\metadata\provider {
    public static function get_metadata(
        \core_privacy\local\metadata\collection $collection
    ): \core_privacy\local\metadata\collection {
        $collection->add_external_location_link('qsock', [
            'userid' => 'privacy:metadata:qsock:userid',
            'login' => 'privacy:metadata:qsock:login',
            'displayname' => 'privacy:metadata:qsock:displayname',
            'role' => 'privacy:metadata:qsock:role',
        ], 'privacy:metadata:qsock');

        return $collection;
    }
}
