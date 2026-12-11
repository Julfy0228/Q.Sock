<?php

$string['pluginname'] = 'Интеграция Q.Sock';
$string['serverurl'] = 'Публичный адрес Q.Sock';
$string['serverurl_desc'] = 'HTTPS-адрес, доступный пользователям в браузере, например https://chat.example.org.';
$string['serverinternalurl'] = 'Внутренний адрес Q.Sock';
$string['serverinternalurl_desc'] = 'Необязательный HTTPS-адрес для запросов из Moodle, если он отличается от публичного. Сертификат на этом адресе тоже должен быть доверенным.';
$string['siteid'] = 'Идентификатор сайта Moodle';
$string['siteid_desc'] = 'Скопируйте идентификатор в Modules:moodle:SiteId в Q.Sock. Сохраните его при обновлениях. Допустимы 1–64 строчные латинские буквы, цифры и дефисы, первый символ — буква или цифра.';
$string['secret'] = 'Общий секрет';
$string['secret_desc'] = 'Укажите один и тот же случайный секрет здесь и в Modules:moodle:SharedSecret в Q.Sock. Длина — минимум 32 байта.';
$string['notconfigured'] = 'Администратору Moodle нужно настроить подключение к Q.Sock.';
$string['servererror'] = 'Q.Sock не смог выполнить запрос (код {$a}).';
$string['invalidresponse'] = 'Q.Sock вернул некорректную ссылку на комнату.';
$string['untitled'] = 'Q.Sock №{$a}';
$string['synclocked'] = 'Синхронизация этого курса уже идёт. Повторите попытку чуть позже.';
$string['synctask'] = 'Синхронизация участников курсов с Q.Sock';
$string['synccoursefailed'] = 'Не удалось синхронизировать курс №{$a} с Q.Sock.';
$string['syncfailed'] = 'Не удалось синхронизировать курсы с Q.Sock. Количество ошибок — {$a}.';
$string['qsock:managecourse'] = 'Получать роль преподавателя в пространстве курса Q.Sock';
$string['privacy:metadata:qsock'] = 'В Q.Sock передаются данные об участии в курсе для работы чатов и голосовых комнат.';
$string['privacy:metadata:qsock:userid'] = 'Идентификатор пользователя Moodle.';
$string['privacy:metadata:qsock:login'] = 'Логин пользователя Moodle.';
$string['privacy:metadata:qsock:displayname'] = 'Отображаемое имя пользователя.';
$string['privacy:metadata:qsock:role'] = 'Роль пользователя в курсе.';
$string['calendartask'] = 'Синхронизация занятий Q.Sock с календарём';
$string['openlessonevent'] = 'Открыть занятие Q.Sock';
$string['calendarupdatefailed'] = 'Не удалось сохранить событие Q.Sock в календаре.';
