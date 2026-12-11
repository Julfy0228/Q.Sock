<?php

defined('MOODLE_INTERNAL') || die();

if ($hassiteconfig) {
    $settings = new admin_settingpage('local_qsock', get_string('pluginname', 'local_qsock'));
    $settings->add(new admin_setting_configtext(
        'local_qsock/serverurl',
        get_string('serverurl', 'local_qsock'),
        get_string('serverurl_desc', 'local_qsock'),
        '',
        PARAM_URL
    ));
    $settings->add(new admin_setting_configtext(
        'local_qsock/serverinternalurl',
        get_string('serverinternalurl', 'local_qsock'),
        get_string('serverinternalurl_desc', 'local_qsock'),
        '',
        PARAM_URL
    ));
    $settings->add(new admin_setting_configtext(
        'local_qsock/siteid',
        get_string('siteid', 'local_qsock'),
        get_string('siteid_desc', 'local_qsock'),
        '',
        PARAM_RAW_TRIMMED
    ));
    $settings->add(new admin_setting_configpasswordunmask(
        'local_qsock/secret',
        get_string('secret', 'local_qsock'),
        get_string('secret_desc', 'local_qsock'),
        ''
    ));
    $ADMIN->add('localplugins', $settings);
}
