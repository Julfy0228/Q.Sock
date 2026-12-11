<?php

require_once(__DIR__ . '/../../config.php');

$id = required_param('id', PARAM_INT);
[$course, $module] = get_course_and_cm_from_cmid($id, 'qsock');
$PAGE->set_url('/mod/qsock/view.php', ['id' => $module->id]);
require_login($course, false, $module);

$context = context_module::instance($module->id);
require_capability('mod/qsock:view', $context);
$activity = $DB->get_record('qsock', ['id' => $module->instance], '*', MUST_EXIST);
$canlaunch = !isguestuser() && $course->id != SITEID && is_enrolled(context_course::instance($course->id), $USER, '', true);

if (data_submitted() && optional_param('launch', false, PARAM_BOOL)) {
    require_sesskey();
    if (!$canlaunch) {
        throw new moodle_exception('enrolmentrequired', 'qsock');
    }
    \core\session\manager::write_close();
    \local_qsock\synchronizer::sync((int)$course->id);
    $url = \local_qsock\client::launch(
        (int)$course->id,
        (int)$USER->id,
        (int)$activity->id,
        \local_qsock\synchronizer::plain_title($activity->name, (int)$activity->id)
    );
    header('Referrer-Policy: no-referrer');
    header('Cache-Control: no-store');
    header('Location: ' . $url, true, 303);
    exit;
}

$PAGE->set_title(format_string($activity->name));
$PAGE->set_heading(format_string($course->fullname));
$PAGE->set_activity_record($activity);
echo $OUTPUT->header();
echo $OUTPUT->heading(format_string($activity->name));
if (trim($activity->intro ?? '') !== '') {
    echo $OUTPUT->box(format_module_intro('qsock', $activity, $module->id), 'generalbox mod_introbox');
}
if (!$canlaunch) {
    echo $OUTPUT->notification(get_string('enrolmentrequired', 'qsock'), 'info');
} else if (!\local_qsock\client::is_configured()) {
    echo $OUTPUT->notification(get_string('notconfigured', 'local_qsock'), 'warning');
} else {
    $url = new moodle_url($PAGE->url, ['launch' => 1]);
    echo $OUTPUT->single_button($url, get_string('openroom', 'qsock'), 'post');
}
echo $OUTPUT->footer();
