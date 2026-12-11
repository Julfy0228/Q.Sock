FROM moodlehq/moodle-php-apache:8.3-bookworm

WORKDIR /var/www/html
COPY --from=moodle-src . /var/www/html/
COPY --from=qsock-plugins /local/qsock /var/www/html/local/qsock
COPY --from=qsock-plugins /mod/qsock /var/www/html/mod/qsock
COPY create-tls.sh start-moodle.sh seed.php /opt/qsock/
