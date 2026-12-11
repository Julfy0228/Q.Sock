<?php

$string['pluginname'] = 'Q.Sock integration';
$string['serverurl'] = 'Public Q.Sock address';
$string['serverurl_desc'] = 'The HTTPS origin users open in their browsers, for example https://chat.example.org.';
$string['serverinternalurl'] = 'Internal Q.Sock address';
$string['serverinternalurl_desc'] = 'Optional HTTPS origin Moodle calls directly when it differs from the public address. This address also requires a trusted TLS certificate.';
$string['siteid'] = 'Moodle site identifier';
$string['siteid_desc'] = 'Copy this identifier to Modules:moodle:SiteId in Q.Sock. Keep it after upgrades. Use 1–64 lowercase letters, digits or hyphens, beginning with a letter or digit.';
$string['secret'] = 'Shared secret';
$string['secret_desc'] = 'Set the same randomly generated secret in Modules:moodle:SharedSecret in Q.Sock. Use at least 32 bytes.';
$string['notconfigured'] = 'The Q.Sock connection must be configured by a site administrator.';
$string['servererror'] = 'Q.Sock could not complete the request (status {$a}).';
$string['invalidresponse'] = 'Q.Sock returned an invalid room link.';
$string['untitled'] = 'Q.Sock #{$a}';
$string['synclocked'] = 'A Q.Sock synchronization is already running for this course. Try again shortly.';
$string['synctask'] = 'Synchronize course membership with Q.Sock';
$string['synccoursefailed'] = 'Q.Sock synchronization failed for course #{$a}.';
$string['syncfailed'] = 'Q.Sock could not synchronize {$a} course(s).';
$string['qsock:managecourse'] = 'Act as an instructor in the Q.Sock course space';
$string['privacy:metadata:qsock'] = 'Q.Sock receives course membership data to provide chat and voice rooms.';
$string['privacy:metadata:qsock:userid'] = 'The Moodle user identifier.';
$string['privacy:metadata:qsock:login'] = 'The Moodle username.';
$string['privacy:metadata:qsock:displayname'] = 'The Moodle display name.';
$string['privacy:metadata:qsock:role'] = 'The user’s role in the course.';
$string['calendartask'] = 'Synchronize scheduled Q.Sock lessons with the calendar';
$string['openlessonevent'] = 'Open the Q.Sock lesson';
$string['calendarupdatefailed'] = 'The Q.Sock calendar event could not be saved.';
