<?php

namespace local_qsock;

defined('MOODLE_INTERNAL') || die();

final class synchronizer {
    public static function managed_courses(): \moodle_recordset {
        global $DB;

        return $DB->get_recordset_sql(
            "SELECT course FROM {qsock} WHERE course <> :siteid
             UNION
             SELECT courseid AS course FROM {local_qsock_courses}",
            ['siteid' => SITEID]
        );
    }

    public static function sync(int $courseid): void {
        global $DB;

        // A course lock makes uploads serialize across the activity, cron, and event tasks.
        $factory = \core\lock\lock_config::get_lock_factory('local_qsock_courses');
        $lock = $factory->get_lock((string)$courseid, 10);
        if (!$lock) {
            throw new \moodle_exception('synclocked', 'local_qsock');
        }

        try {
            $saved = $DB->get_record('local_qsock_courses', ['courseid' => $courseid]);
            $managed = $courseid !== SITEID && $DB->record_exists('qsock', ['course' => $courseid]);
            $course = $managed ? $DB->get_record('course', ['id' => $courseid], 'id,fullname') : false;
            if (!$course) {
                if ($saved) {
                    // A removed course or its last deleted activity must revoke access to the space.
                    client::sync($courseid, $saved->name, []);
                    $DB->delete_records('local_qsock_courses', ['id' => $saved->id]);
                }
                return;
            }

            $name = self::plain_title($course->fullname, $courseid);
            if (!$saved) {
                $DB->insert_record('local_qsock_courses', (object)['courseid' => $courseid, 'name' => $name]);
            } else if ($saved->name !== $name) {
                $DB->set_field('local_qsock_courses', 'name', $name, ['id' => $saved->id]);
            }

            $context = \context_course::instance($courseid);
            $members = [];
            $fields = 'u.id,u.username,u.firstname,u.lastname,u.firstnamephonetic,u.lastnamephonetic,'
                . 'u.middlename,u.alternatename,u.suspended,u.deleted';
            foreach (get_enrolled_users($context, '', 0, $fields, 'u.id', 0, 0, true) as $user) {
                if ($user->deleted || $user->suspended || isguestuser($user)) {
                    continue;
                }
                $members[] = [
                    'id' => (string)$user->id,
                    'login' => $user->username,
                    'displayName' => fullname($user),
                    'role' => has_capability('local/qsock:managecourse', $context, $user, false) ? 'teacher' : 'student',
                ];
            }

            client::sync($courseid, $name, $members, self::groups($courseid, $members));
        } finally {
            $lock->release();
        }
    }

    private static function groups(int $courseid, array $members): array {
        global $DB;
        $enrolled = array_fill_keys(array_column($members, 'id'), true);
        $groups = [];
        foreach ($DB->get_records('groups', ['courseid' => $courseid], 'id', 'id,name') as $group) {
            $groups[$group->id] = [
                'id' => (string)$group->id,
                'name' => self::plain_title($group->name, (int)$group->id),
                'members' => [],
            ];
        }
        $memberships = $DB->get_recordset_sql(
            "SELECT gm.groupid, gm.userid
               FROM {groups_members} gm JOIN {groups} g ON g.id = gm.groupid
              WHERE g.courseid = :courseid",
            ['courseid' => $courseid]
        );
        try {
            foreach ($memberships as $member) {
                if (isset($enrolled[$member->userid], $groups[$member->groupid])) {
                    $groups[$member->groupid]['members'][] = (string)$member->userid;
                }
            }
        } finally {
            $memberships->close();
        }
        return array_values($groups);
    }

    public static function plain_title(string $name, int $id): string {
        $title = trim(html_entity_decode(strip_tags($name), ENT_QUOTES | ENT_HTML5, 'UTF-8'));
        return $title === '' ? get_string('untitled', 'local_qsock', $id) : $title;
    }
}
