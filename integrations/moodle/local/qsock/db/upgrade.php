<?php

defined('MOODLE_INTERNAL') || die();

function xmldb_local_qsock_upgrade(int $oldversion): bool {
    global $DB;

    if ($oldversion < 2026120700) {
        $manager = $DB->get_manager();
        $table = new xmldb_table('local_qsock_courses');
        $table->add_field('id', XMLDB_TYPE_INTEGER, '10', null, XMLDB_NOTNULL, XMLDB_SEQUENCE);
        $table->add_field('courseid', XMLDB_TYPE_INTEGER, '10', null, XMLDB_NOTNULL);
        $table->add_field('name', XMLDB_TYPE_CHAR, '255', null, XMLDB_NOTNULL);
        $table->add_key('primary', XMLDB_KEY_PRIMARY, ['id']);
        $table->add_key('courseid', XMLDB_KEY_UNIQUE, ['courseid']);
        if (!$manager->table_exists($table)) {
            $manager->create_table($table);
        }
        if (!get_config('local_qsock', 'siteid')) {
            set_config('siteid', bin2hex(random_bytes(16)), 'local_qsock');
        }
        upgrade_plugin_savepoint(true, 2026120700, 'local', 'qsock');
    }

    if ($oldversion < 2026120800) {
        $manager = $DB->get_manager();
        $table = new xmldb_table('local_qsock_lessons');
        $table->add_field('id', XMLDB_TYPE_INTEGER, '10', null, XMLDB_NOTNULL, XMLDB_SEQUENCE);
        $table->add_field('lessonid', XMLDB_TYPE_CHAR, '36', null, XMLDB_NOTNULL);
        $table->add_field('courseid', XMLDB_TYPE_INTEGER, '10', null, XMLDB_NOTNULL);
        $table->add_field('eventid', XMLDB_TYPE_INTEGER, '10', null, XMLDB_NOTNULL);
        $table->add_field('timestart', XMLDB_TYPE_INTEGER, '10', null, XMLDB_NOTNULL);
        $table->add_key('primary', XMLDB_KEY_PRIMARY, ['id']);
        $table->add_key('lessonid', XMLDB_KEY_UNIQUE, ['lessonid']);
        $table->add_key('courseid', XMLDB_KEY_FOREIGN, ['courseid'], 'course', ['id']);
        if (!$manager->table_exists($table)) {
            $manager->create_table($table);
        }
        upgrade_plugin_savepoint(true, 2026120800, 'local', 'qsock');
    }

    return true;
}
