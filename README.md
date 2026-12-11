# Q.Sock

## Сборка релиза

GitHub Actions публикует сервер по тегам `server/v*`, а `Q.Sock.Shared.dll` — по тегам `shared/v*`.
Shared не публикуется в NuGet. Для внешнего плагина используется DLL совместимой версии.


Из корня репозитория запусти с .NET 10 SDK и PowerShell 7.2+:

```powershell
pwsh -File Tools/Build/Build.ps1
```

Скрипт прогоняет `Q.Sock.Server.Tests` для сервера и `Q.Sock.Plugins.Moodle.Tests` для Moodle.
Архивы появляются в `artifacts/release`.
С помощью `-Target win-x64`, `-Target linux-x64` или `-Target moodle` можно собрать один архив.

| Архив | Содержимое |
| --- | --- |
| `qsock-server-win-x64.zip` | Сервер, рантайм .NET и `install.ps1` |
| `qsock-server-linux-x64.zip` | Сервер, рантайм .NET и `install.sh` |
| `qsock-moodle.zip` | `local_qsock.zip` и `mod_qsock.zip` для Moodle, `Q.Sock.Plugins.Moodle.dll` для Q.Sock |

После распаковки серверного ZIP запусти `install.ps1` с правами администратора Windows
или `sudo bash install.sh` на Linux с systemd. По умолчанию сервер слушает
`http://127.0.0.1:5000`. Для доступа извне настрой HTTPS на обратном прокси.
Windows запускает Q.Sock через планировщик задач, Linux — через `qsock.service`.

Конфигурация Windows лежит в `%ProgramData%\Q.Sock\instance.json`, состояние и вложения — в соседних
папках `state` и `storage`. На Linux конфигурация лежит в `/etc/qsock/instance.json`,
а состояние и вложения — в `/var/lib/qsock`. Эти каталоги сохраняются при обновлении.

Сервер при старте ищет DLL плагинов в папке `Plugins` и в её непосредственных подпапках.
Плагин предоставляет открытый класс `ServerModule` и объявляет свой идентификатор в его `Manifest`.
Отключить установленный плагин можно через `Modules:<id>:Enabled=false`.
Для установки через скрипты это `%ProgramData%\Q.Sock\Plugins` или `/etc/qsock/Plugins`.
При запуске без отдельного `instance.json` папка `Plugins` лежит рядом с сервером.
Путь можно указать в `Plugins:Directory`. При обновлении замени прежнюю DLL и перезапусти Q.Sock.

## Разработка внешних плагинов

Полное руководство, стандарт именования и шаблоны: [PLUGINS.md](PLUGINS.md).

Контракты расположены в `Q.Sock.Shared.Plugins`. Плагин не должен ссылаться на `Q.Sock.Server.dll`.
Для сборки Moodle только с готовой DLL:

```powershell
dotnet build Q.Sock.Plugins.Moodle/Q.Sock.Plugins.Moodle.csproj -c Release -p:QSockSharedDll=/absolute/path/Q.Sock.Shared.dll
```

Сервер и плагин должны использовать совместимые версии Shared и EF Core. Плагины выполняются внутри
процесса сервера и являются доверенным кодом, а не изолированной песочницей. Moodle использует
свою MariaDB; серверный модуль использует таблицы SQLite Q.Sock через `IPluginDatabase`.

## Установка на существующий Moodle

Плагины рассчитаны на Moodle 4.5 и новее.

1. Разверни обычный сервер Q.Sock. Распакуй `qsock-moodle.zip` и скопируй
   `Q.Sock.Plugins.Moodle.dll` в папку `Plugins` сервера.
   В конфигурации сервера задай `Modules:moodle:SiteId` и `Modules:moodle:SharedSecret`.
   Интеграция Moodle заработает после настройки этих полей и перезапуска Q.Sock. Идентификатор содержит
   до 64 строчных латинских букв, цифр или дефисов и начинается с буквы или цифры.
   Секрет должен содержать минимум 32 байта.
2. В установщике плагинов Moodle загрузи сначала `local_qsock.zip`, затем `mod_qsock.zip`.
3. В настройках плагина Q.Sock в Moodle укажи публичный адрес сервера HTTPS,
   тот же идентификатор сайта и секрет. Внутренний адрес HTTPS можно задать отдельно
   для запросов из Moodle. Адрес и порт должны быть разрешены настройками HTTP-безопасности
   Moodle. PHP должен доверять сертификату по этому адресу.
4. Добавь в курс элемент Q.Sock. После входа из него открывается комната с
   привязанным текстовым каналом. Голос включается кнопкой звонка в Q.Sock.
   Для звонков нужен настроенный LiveKit. Если адрес для серверных запросов
   отличается от публичного `LiveKit:Url`, укажи `LiveKit:ServiceUrl`.

Пользователи Moodle входят в связанные учётные записи Q.Sock по одноразовой ссылке.
Запись на курс даёт доступ к его пространству. Преподаватель получает роль модератора курса,
студент — участника. Для фоновой синхронизации участников должен работать cron Moodle.

В веб-клиенте доступные пункты загружаются из `/api/modules` после входа. Преподаватель
может планировать занятия, назначать подгруппы и выбирать получателей звонка.
Moodle переносит расписание в календарь при запуске задачи синхронизации.
Напоминание появляется в текстовом канале комнаты перед занятием.

## Локальный стенд Moodle

Стенд поднимает Moodle 4.5, MariaDB, Linux-сборку Q.Sock и LiveKit. Нужен Docker
с Linux-контейнерами. Собери Linux-архив и комплект Moodle, затем запусти Compose:

```powershell
./Tools/Build/Build.ps1 -Target linux-x64,moodle
Expand-Archive artifacts/release/qsock-server-linux-x64.zip artifacts/moodle-test -Force
Expand-Archive artifacts/release/qsock-moodle.zip artifacts/moodle-test/moodle -Force
New-Item -ItemType Directory -Force artifacts/moodle-test/Plugins | Out-Null
Copy-Item artifacts/moodle-test/moodle/Q.Sock.Plugins.Moodle.dll artifacts/moodle-test/Plugins
docker compose -f Tools/Moodle/compose.yaml up -d --build
```

Открой [Moodle](http://localhost:18091) и зайди как `teacher` или `student` с паролем
`Moodle-Test-Only!42`. В курсе «Курс Q.Sock» открой «Семинар Q.Sock».
Q.Sock доступен на [localhost:17246](https://localhost:17246). Для проверки в браузере
можно экспортировать корневой сертификат командой
`docker compose -f Tools/Moodle/compose.yaml cp proxy:/tls/ca.crt ./artifacts/moodle-test/ca.crt`
и добавить его в доверенные сертификаты тестового профиля. Останавливай стенд
командой `docker compose -f Tools/Moodle/compose.yaml down`.

После изменения состава курса можно запустить cron вручную командой
`docker compose -f Tools/Moodle/compose.yaml exec -u www-data moodle php admin/cli/cron.php`.
