# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
RUN apt-get update && apt-get install -y --no-install-recommends python3 \
    && rm -rf /var/lib/apt/lists/* \
    && dotnet workload install wasm-tools
WORKDIR /src
COPY . .
RUN dotnet publish Q.Sock.Browser/Q.Sock.Browser.csproj -c Release -m:1 -nr:false \
    && mkdir -p Q.Sock.Server/wwwroot/avalonia \
    && cp -a Q.Sock.Browser/bin/Release/net10.0-browser/publish/wwwroot/. Q.Sock.Server/wwwroot/avalonia/
RUN dotnet publish Q.Sock.Server/Q.Sock.Server.csproj -c Release -r linux-x64 --self-contained true -o /out/server -m:1 -nr:false \
    && dotnet build Q.Sock.Server.Plugins.Moodle/Q.Sock.Server.Plugins.Moodle.csproj -c Release -m:1 -nr:false \
    && dotnet build Q.Sock.Plugins.Moodle/Q.Sock.Plugins.Moodle.csproj -c Release -m:1 -nr:false \
    && dotnet publish Tools/ModulePack/ModulePack.csproj -c Release -r linux-x64 --self-contained true -o /out/packer -m:1 -nr:false \
    && mkdir -p /out/server/server-plugins/moodle /out/server/client-modules /out/client-plugin \
    && cp Q.Sock.Server.Plugins.Moodle/bin/Release/net10.0/Q.Sock.Server.Plugins.Moodle.dll \
          Q.Sock.Server.Plugins.Moodle/bin/Release/net10.0/Q.Sock.Server.Plugins.Moodle.deps.json /out/server/server-plugins/moodle/ \
    && cp Q.Sock.Plugins.Moodle/bin/Release/net10.0/Q.Sock.Plugins.Moodle.dll /out/client-plugin/
COPY <<'JSON' /out/server/server-plugins/moodle/module.json
{
  "id": "moodle",
  "assembly": "Q.Sock.Server.Plugins.Moodle.dll",
  "entryType": "Q.Sock.Server.Plugins.Moodle.MoodleModule",
  "apiVersion": 1
}
JSON

FROM ghcr.io/moodlehq/moodle-php-apache:8.2-bookworm
RUN apt-get update && apt-get install -y --no-install-recommends curl util-linux libicu72 libssl3 zlib1g \
    && rm -rf /var/lib/apt/lists/* && a2enmod proxy proxy_http proxy_wstunnel
COPY --from=moodle-src / /var/www/html/
COPY integrations/moodle/local/qsock/ /var/www/html/local/qsock/
COPY integrations/moodle/mod/qsock/ /var/www/html/mod/qsock/
COPY --from=build /out/server/ /var/www/html/local/qsock/server/
COPY --from=build /out/packer/ /opt/qsock-packer/
COPY --from=build /out/client-plugin/ /opt/qsock-client-plugin/
COPY <<'APACHE' /etc/apache2/ports.conf
Listen 8091
Listen 5211
APACHE
COPY <<'APACHE' /etc/apache2/sites-available/000-default.conf
<VirtualHost *:8091>
  DocumentRoot /var/www/html
  <Directory /var/www/html/local/qsock/server>
    Require all denied
  </Directory>
</VirtualHost>
<VirtualHost *:5211>
  ProxyPreserveHost On
  ProxyPass / http://127.0.0.1:5210/ upgrade=websocket
  ProxyPassReverse / http://127.0.0.1:5210/
</VirtualHost>
APACHE
COPY <<'PHP' /var/www/html/config.php
<?php
global $CFG;
$CFG = new stdClass();
$CFG->dbtype = 'mariadb';
$CFG->dblibrary = 'native';
$CFG->dbhost = 'db';
$CFG->dbname = 'moodle';
$CFG->dbuser = 'moodle';
$CFG->dbpass = getenv('MOODLE_DB_PASSWORD');
$CFG->prefix = 'mdl_';
$CFG->dboptions = ['dbport' => '3306', 'dbcollation' => 'utf8mb4_unicode_ci'];
$CFG->wwwroot = 'http://127.0.0.1:8091';
$CFG->dataroot = '/var/moodledata';
$CFG->admin = 'admin';
$CFG->directorypermissions = 0770;
require_once(__DIR__ . '/lib/setup.php');
PHP
COPY <<'PHP' /opt/seed-qsock-moodle.php
<?php
define('CLI_SCRIPT', true);
require '/var/www/html/config.php';
require_once($CFG->dirroot . '/course/lib.php');
require_once($CFG->dirroot . '/course/modlib.php');
require_once($CFG->dirroot . '/user/lib.php');

\core\session\manager::set_user(get_admin());
set_config('enablewebservices', '1');
set_config('webserviceprotocols', 'rest');
$accountRole = $DB->get_field('role', 'id', ['shortname' => 'user'], MUST_EXIST);
foreach (['moodle/webservice:createtoken', 'webservice/rest:use'] as $capability) {
    assign_capability($capability, CAP_ALLOW, $accountRole, context_system::instance()->id, true);
}

$course = $DB->get_record('course', ['shortname' => 'QSOCK101']);
if (!$course) {
    $category = core_course_category::get_default();
    $course = create_course((object)[
        'fullname' => 'Управление данными', 'shortname' => 'QSOCK101',
        'category' => $category->id, 'format' => 'topics', 'visible' => 1,
    ]);
}

$manual = enrol_get_plugin('manual');
$instance = $DB->get_record('enrol', ['courseid' => $course->id, 'enrol' => 'manual'], '*', MUST_EXIST);
foreach (['teacher' => 'editingteacher', 'student' => 'student'] as $username => $role) {
    $account = $DB->get_record('user', ['username' => $username, 'mnethostid' => $CFG->mnet_localhost_id]);
    if (!$account) {
        $account = (object)[
            'username' => $username, 'auth' => 'manual', 'confirmed' => 1,
            'firstname' => $username === 'teacher' ? 'Преподаватель' : 'Студент',
            'lastname' => 'Демо', 'email' => $username . '@example.invalid',
            'password' => getenv('QSOCK_DEMO_' . strtoupper($username) . '_PASSWORD'),
            'mnethostid' => $CFG->mnet_localhost_id,
        ];
        $account->id = user_create_user($account);
    }
    $roleId = $DB->get_field('role', 'id', ['shortname' => $role], MUST_EXIST);
    $manual->enrol_user($instance, $account->id, $roleId);
}

$activity = $DB->get_record('qsock', ['course' => $course->id, 'name' => 'Учебная комната Q.Sock']);
if (!$activity) {
    $module = $DB->get_record('modules', ['name' => 'qsock'], '*', MUST_EXIST);
    add_moduleinfo((object)[
        'modulename' => 'qsock', 'module' => $module->id, 'section' => 0, 'visible' => 1,
        'name' => 'Учебная комната Q.Sock', 'intro' => '', 'introformat' => FORMAT_HTML, 'callid' => '',
    ], $course);
}
printf("Demo course: %s/course/view.php?id=%d\n", $CFG->wwwroot, $course->id);
PHP
COPY <<'SH' /opt/start-qsock-demo.sh
#!/bin/bash
set -euo pipefail

mkdir -p /var/moodledata
chown www-data:www-data /var/moodledata
cd /var/www/html
if [ ! -e /var/moodledata/.installed ]; then
  if [ ! -s /var/moodledata/.admin-password ]; then
    (umask 077; php -r 'echo "Demo!", bin2hex(random_bytes(20));' > /var/moodledata/.admin-password)
  fi
  runuser -u www-data -- php admin/cli/install_database.php --agree-license \
    --fullname='Демонстрационный учебный сайт Q.Sock' --shortname='Q.Sock Demo' \
    --adminuser=admin --adminpass="$(cat /var/moodledata/.admin-password)" --adminemail=admin@example.invalid
  touch /var/moodledata/.installed
else
  runuser -u www-data -- php admin/cli/upgrade.php --non-interactive
fi
runuser -u www-data -- php /opt/seed-qsock-moodle.php

bundle=/var/www/html/local/qsock/server
mkdir -p "$bundle/client-modules" /var/moodledata/qsock-demo-keys
chown -R www-data:www-data "$bundle/client-modules" /var/moodledata/qsock-demo-keys
runuser -u www-data -- /opt/qsock-packer/Q.Sock.Tools.ModulePack \
  /opt/qsock-client-plugin/Q.Sock.Plugins.Moodle.dll "$bundle/client-modules" \
  /var/moodledata/qsock-demo-keys/publisher.pem moodle 1.0.3 'Планирование занятий Moodle' \
  Q.Sock.Plugins.Moodle.MoodleClientPlugin lesson-planning

apache2-foreground &
apache_pid=$!
runuser -u www-data -- php local/qsock/cli/server.php --public-url=http://127.0.0.1:5211 &
qsock_pid=$!
stop() {
  runuser -u www-data -- php local/qsock/cli/server.php --stop || true
  kill -TERM "$apache_pid" 2>/dev/null || true
  wait "$qsock_pid" "$apache_pid" 2>/dev/null || true
}
trap stop EXIT
trap 'exit 0' TERM INT
wait -n "$apache_pid" "$qsock_pid"
SH
RUN chmod 0755 /opt/start-qsock-demo.sh
