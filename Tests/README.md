# Tests — тесты Q.Sock (NUnit)

Папка `Tests` содержит NUnit-проекты, браузерные проверки (Node.js), PHP-проверки
интеграции с Moodle и Python-скрипты сквозных сценариев.

## Структура

```text
Tests/
├── Core/       — Q.Sock.Tests.Core: клиент, токены, аватары, темы, QR, синтаксис, документация
├── Plugins/    — Q.Sock.Tests.Plugins: доверие, подпись, кэш, установка, серверные модули
├── Server/     — Q.Sock.Tests.Server: сервисы на SQLite в памяти, лимиты, пароли
├── Signaling/  — Q.Sock.Tests.Signaling: интеграционные сценарии SignalR с живым сервером
├── UI/         — Q.Sock.Tests.UI: Avalonia.Headless.NUnit + экспорт PNG
├── Browser/    — Node.js-тесты (.test.mjs) и страница ручных проверок WebRTC
├── Moodle/     — checks.php: проверки PHP-интеграции
├── Load/       — нагрузочные инструменты (ApiLoad, MediaLoad, load_livekit.ps1)
├── TestBuildEnvironment.cs — общая логика поиска сборок в фактической конфигурации
├── api_smoke.py, moodle_smoke.py, embedded_server_smoke.py, ...  — сквозные сценарии
├── run_checks.py      — оркестратор: dotnet test + TRX + Node + PHP + Python
└── README.md
```

HTML-отчёты и отдельный генератор отчётности удалены: результаты смотрятся в
коноли (потоковый вывод `run_checks.py`), в Test Explorer Visual Studio и в TRX.

## Быстрый старт

Требования: .NET SDK 10, Node.js (браузерные проверки), PHP-CLI (только
`checks.php`), Python 3 (сквозные сценарии). Тестовые проекты уже зарегистрированы
в `Q.Sock.slnx`, решение менять не нужно; тесты запускаются по отдельным проектам.

```powershell
dotnet test Tests/Core/Core.csproj --logger trx
dotnet test Tests/Plugins/Plugins.csproj --logger trx
dotnet test Tests/Server/Server.csproj --logger trx
dotnet test Tests/UI/UI.csproj --logger trx
dotnet test Tests/Signaling/Signaling.csproj --logger trx
python Tests/run_checks.py --unit-only
python Tests/run_checks.py
```

В Visual Studio тесты обнаруживаются обозревателем тестов (NUnit Test Adapter
указан в проектах). Интеграционные тесты запускаются и из обозревателя: стенд
поднимается автоматически.

## Категории тестов

- `Unit` — проверки в памяти (Core, Plugins, Server, часть Core-классов UI-логики).
- `Integration` — Signaling (живой сервер) и CourseAudience (сценарий Moodle).
- `UI` — головные Avalonia-тесты.
- `Security` — подписи и доверие плагинов, валидация паролей.

Фильтр примеров: `dotnet test Tests/Server --filter "TestCategory=Security"`.

## Конфигурация сборки Debug/Release

`PluginTestBase` и `SignalingFixture` определяют фактическую конфигурацию сборки
по метаданным тестовой сборки (`AssemblyMetadata "Configuration"` = `$(Configuration)`,
генерируется MSBuild), поэтому Release-тесты не подхватывают старую Debug-сборку.
Явные пути переопределяются переменными окружения: `QSOCK_SERVER_DLL`,
`QSOCK_MOODLE_PLUGIN_DLL`, `QSOCK_PLUGIN_FIXTURE_DLL`, а конфигурация —
`QSOCK_BUILD_CONFIGURATION`. Пример запуска в Release:

```powershell
dotnet build Tests/Signaling/Signaling.csproj -c Release
dotnet test Tests/Signaling/Signaling.csproj -c Release --no-build
python Tests/run_checks.py --configuration Release
```

## Интеграционный стенд Signaling

`Tests/Signaling` использует `SignalingFixture`:

1. Если задана переменная `QSOCK_TEST_URL` — тесты идут против указанного сервера.
2. Иначе автоматически запускается изолированный `Q.Sock.Server` (временная БД SQLite,
   каталог состояния и плагины; `Moodle__Enabled=false`) с ожиданием `/health`;
   stdout/stderr сервера читаются асинхронно (буферы каналов не заполняются).
   Требуется собранный сервер в той же конфигурации, что и тесты.
3. Если обязательное окружение недоступно, тест явно сообщает об этом (Assert.Fail),
   а не молча пропускается. Пропуск не считается прохождением.

`CourseAudienceTests` помечен `[Explicit]` и запускается сценарием `moodle_smoke.py`,
который готовит временный JSON-файл и передаёт путь в `QSOCK_COURSE_AUDIENCE_FILE`
(файл удаляется в finally и не архивируется). При экспорте TRX сценарий сохраняет
отдельный TRX с уникальным именем (`course-audience-<id>.trx`), не перезаписывая
результат основного Signaling, и проверяет фактическое выполнение ровно одного
теста (по сводке NUnit, не только по коду возврата).

## run_checks.py

Оркестратор последовательно выполняет этапы: сборка, NUnit-проекты
(`dotnet test -c <конфигурация>` с TRX), Node.js-тесты, PHP-проверки, а в полном
режиме — подпись клиентских модулей, два изолированных сервера, REST-сценарий,
интеграцию Moodle с CourseAudience, Signaling и подписанный обратный вызов
календаря. Вывод каждого этапа транслируется в консоль в реальном времени и
одновременно пишется в журнал этапа; итог — сводная таблица с числами NUnit-проверок,
статусами PASS/FAIL/NOT RUN и точным путём к журналам.

```text
python Tests/run_checks.py --unit-only   # NUnit Core/Plugins/Server/UI + Node + PHP
python Tests/run_checks.py               # всё: стенд, REST, Moodle, Signaling, календарь
python Tests/run_checks.py --no-build     # не собирать (сборки должны быть готовы)
python Tests/run_checks.py --no-restore  # сборка без восстановления пакетов
python Tests/run_checks.py --configuration Release
python Tests/run_checks.py --dotnet <путь> --node <путь> --php <путь>
python Tests/run_checks.py --timeout 900
```

Честность результатов:

- `--unit-only` запускает Core/Plugins/Server/UI — в них входят и компонентные,
  и UI-проверки (Avalonia.Headless), это не только «юниты».
- Отсутствие обязательного инструмента (node/php/dotnet) помечается NOT RUN и
  успехом полного прогона не считается: итоговый код возврата ненулевой.
- Ноль обнаруженных NUnit-проверок в проекте — FAIL, а не PASS.
- Итоговый PASS печатается только при успехе ВСЕХ обязательных этапов; результат
  обратного вызова календаря фиксируется отдельным этапом.
- Частичные сбои не прерывают прогон: сводка сохраняется, код возврата ненулевой.
- Нагрузочные испытания автоматически не запускаются (см. Tests/Load/README.md).

## Снимки экрана (PNG)

`UiCaptureTests` выгружает снимки (вход, занятие, настройки, оформление, рабочая
область, палитра аватаров, галерея иконок) в каталог `QSOCK_UI_CAPTURE_DIR`
(по умолчанию `Tests/artifacts/ui-captures`). Для успешных прогонов снимки —
подтверждение результата: приложите их к отчёту.

```powershell
$env:QSOCK_UI_CAPTURE_DIR = "C:\qsock\artifacts\verification\icons"
dotnet test Tests/UI/UI.csproj
```

## Нагрузочные испытания

Инструменты не запускаются автоматически; см. `Tests/Load/README.md`:
`ApiLoad` (50 подключённых пользователей по SignalR, 10 сообщений/с, p50/p95/p99
HTTP и доставки), `MediaLoad` (30 WebRTC-участников с токенами Q.Sock, отказ
31-му; требует LiveKit-стенд и `npm install` в Tests/Load/MediaLoad),
`load_livekit.ps1` (ступени 5/15/30 через `lk perf load-test`).

## Служебные сценарии

- `serve_browser_checks.py` — статическая страница `Browser/index.html` для ручных
  проверок WebRTC/IndexedDB в браузере.
- `serve_frontend_checks.py` — поднимает сервер Q.Sock для проверки браузерного
  клиента (`--dotnet` обязателен).
- `embedded_server_smoke.py`, `moodle_assets.py`, `moodle_real_setup.py` —
  специализированные проверки встраиваемого сервера и ресурсов Moodle.
