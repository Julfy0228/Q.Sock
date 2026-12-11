#!/bin/sh
set -eu
cd /var/www/html
install -m 644 /tls/ca.crt /usr/local/share/ca-certificates/qsock-moodle-test.crt
update-ca-certificates

if [ ! -f /var/moodledata/config.php ]; then
    install -d -o www-data -g www-data -m 770 /var/moodledata
    php admin/cli/install.php --non-interactive --agree-license --lang=en \
        --wwwroot=http://localhost:18091 --dataroot=/var/moodledata \
        --dbtype=mariadb --dbhost=db --dbname=moodle --dbuser=moodle --dbpass=fixture-moodle-database \
        --fullname='Q.Sock Moodle test' --shortname=qsocktest --adminuser=admin \
        --adminpass='Moodle-Test-Only!42' --adminemail=admin@example.test
    install -g www-data -m 640 config.php /var/moodledata/config.php
fi

install -g www-data -m 640 /var/moodledata/config.php config.php
php admin/cli/upgrade.php --non-interactive
php /opt/qsock/seed.php
exec apache2-foreground
