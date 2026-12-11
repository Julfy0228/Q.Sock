<?php
// Fixtures for the local Compose project.
define('CLI_SCRIPT', true);
require('/var/www/html/config.php');
require_once($CFG->dirroot . '/course/modlib.php');
require_once($CFG->dirroot . '/user/lib.php');
require_once($CFG->dirroot . '/group/lib.php');

\core\session\manager::set_user(get_admin());

set_config('serverurl', 'https://localhost:17246', 'local_qsock');
set_config('serverinternalurl', 'https://qsock', 'local_qsock');
set_config('siteid', 'qsock-test', 'local_qsock');
set_config('secret', 'qsock-moodle-fixture-for-local-use-only', 'local_qsock');

$course = $DB->get_record('course', ['shortname' => 'qsock-test']);
if (!$course) {
    $course = create_course((object) [
        'fullname' => 'Курс Q.Sock',
        'shortname' => 'qsock-test',
        'category' => core_course_category::get_default()->id,
    ]);

    $enrol = enrol_get_plugin('manual');
    $instance = null;
    foreach (enrol_get_instances($course->id, true) as $candidate) {
        if ($candidate->enrol === 'manual') {
            $instance = $candidate;
            break;
        }
    }
    if (!$instance) {
        throw new RuntimeException('Manual enrolment is unavailable');
    }

    foreach (['editingteacher' => 'teacher', 'student' => 'student'] as $role => $name) {
        $user = $DB->get_record('user', ['username' => $name]);
        if (!$user) {
            $id = user_create_user((object) [
                'username' => $name,
                'password' => 'Moodle-Test-Only!42',
                'firstname' => ucfirst($name),
                'lastname' => 'Q.Sock',
                'email' => "$name@example.test",
                'auth' => 'manual',
                'confirmed' => 1,
                'mnethostid' => $CFG->mnet_localhost_id,
            ]);
        } else {
            $id = $user->id;
        }
        $roleid = $DB->get_field('role', 'id', ['shortname' => $role], MUST_EXIST);
        $enrol->enrol_user($instance, $id, $roleid);
    }
}

$cm = get_coursemodules_in_course('qsock', $course->id);
if (!$cm) {
    [, , , , $module] = prepare_new_moduleinfo_data($course, 'qsock', 0);
    $module->name = 'Семинар Q.Sock';
    add_moduleinfo($module, $course);
}

$group = $DB->get_record('groups', ['courseid' => $course->id, 'name' => 'Группа 1']);
$groupid = $group ? $group->id : groups_create_group((object) ['courseid' => $course->id, 'name' => 'Группа 1']);
$student = $DB->get_record('user', ['username' => 'student', 'mnethostid' => $CFG->mnet_localhost_id], 'id', MUST_EXIST);
if (is_enrolled(context_course::instance($course->id), $student, '', true)) {
    groups_add_member($groupid, $student->id);
}
