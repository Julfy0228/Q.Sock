<?php

require_once(__DIR__ . '/../../config.php');

$id = required_param('id', PARAM_INT);
$course = get_course($id);
$PAGE->set_url('/mod/qsock/index.php', ['id' => $id]);
require_login($course);

$PAGE->set_title(get_string('modulenameplural', 'qsock'));
$PAGE->set_heading(format_string($course->fullname));
echo $OUTPUT->header();
foreach (get_fast_modinfo($course)->get_instances_of('qsock') as $module) {
    if (!$module->uservisible || !has_capability('mod/qsock:view', $module->context)) {
        continue;
    }
    echo html_writer::div(html_writer::link($module->url, format_string($module->name)));
}
echo $OUTPUT->footer();
