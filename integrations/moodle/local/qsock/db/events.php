<?php

defined('MOODLE_INTERNAL') || die();

$courseevents = [
    \core\event\course_updated::class,
    \core\event\course_deleted::class,
    \core\event\role_assigned::class,
    \core\event\role_unassigned::class,
    \core\event\user_enrolment_created::class,
    \core\event\user_enrolment_updated::class,
    \core\event\user_enrolment_deleted::class,
    \core\event\group_created::class,
    \core\event\group_updated::class,
    \core\event\group_deleted::class,
    \core\event\group_member_added::class,
    \core\event\group_member_removed::class,
];

$observers = array_map(static function (string $eventname): array {
    return ['eventname' => $eventname, 'callback' => '\local_qsock\observer::course_changed'];
}, $courseevents);

foreach ([
    \core\event\course_module_created::class,
    \core\event\course_module_updated::class,
    \core\event\course_module_deleted::class,
] as $eventname) {
    $observers[] = ['eventname' => $eventname, 'callback' => '\local_qsock\observer::module_changed'];
}
