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
├── api_smoke.py, moodle_smoke.py, embedded_server_smoke.py, ...  — сквозные сценарии
├── run_checks.py      — оркестратор: dotnet test + TRX + Node + PHP + Python
├── generate_report.py — HTML-отчёт по TRX и журналам
├── MIGRATION.md       — карта переноса с консольных тестов и список дефектов
└── README.md
```

## Быстрый старт

Требования: .NET SDK 10, Node.js (браузерные проверки), PHP-CLI (только `checks.php`),
Python 3 (сквозные сценарии). Пути тестовых проектов уже зарегистрированы в
`Q.Sock.slnx`, решение менять не нужно; тесты запускаются по отдельным проектам
(сборка всего решения не требуется и не устанавливает мобильные/браузерные workloads).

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

## Интеграционный стенд Signaling

`Tests/Signaling` использует `SignalingFixture`:

1. Если задана переменная `QSOCK_TEST_URL` — тесты идут против указанного сервера.
2. Иначе автоматически запускается изолированный `Q.Sock.Server` (временная БД SQLite,
   каталог состояния и плагины; `Moodle__Enabled=false`) с ожиданием `/health`.
   Требуется собранный сервер: `dotnet build Q.Sock.Server`.
3. Если обязательное окружение недоступно, тест явно сообщает об этом (Assert.Fail),
   а не молча пропускается. Пропуск не считается прохождением.

`CourseAudienceTests` помечен `[Explicit]` и запускается сценарием `moodle_smoke.py`,
который готовит временный JSON-файл и передаёт путь в `QSOCK_COURSE_AUDIENCE_FILE`
(замена прежней передачи данных через stdin).

## run_checks.py

```text
python Tests/run_checks.py --unit-only   # NUnit Core/Plugins/Server/UI + Node + PHP
python Tests/run_checks.py               # всё: стенд, REST, Moodle, Signaling, календарь
python Tests/run_checks.py --no-build    # не собирать (сборки должны быть готовы)
python Tests/run_checks.py --no-restore  # сборка без восстановления пакетов
python Tests/run_checks.py --dotnet <путь> --node <путь> --php <путь>
```

Каждый NUnit-проект запускается `dotnet test --logger trx` с TRX в
`artifacts/verification/<id>/trx`; итоговый HTML — `generate_report.py`
(`report.html`). Упавшие проверки не прерывают сценарий и суммируются в конце;
выходной код скрипта ненулевой, если хотя бы одна проверка упала.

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
`ApiLoad` (50 пользователей, 10 сообщений/с, p50/p95/p99), `MediaLoad`
(30 участников + отказ 31-му; требует LiveKit-стенд), `load_livekit.ps1`
(ступени 5/15/30 синтетических потоков через LiveKit CLI).

## Известные ограничения и дефекты

Актуальный список — `Tests/MIGRATION.md`, раздел 8. Вкратце: клиентская форма
регистрации принимает пароли короче 8 символов (фиксируется падающим тестом;
сервер по ТЗ требует 8); нагрузочные испытания LiveKit требуют разрешённый
SFU-стенд; PHP-проверкам нужен установленный PHP.

## Служебные сценарии

- `serve_browser_checks.py` — статическая страница `Browser/index.html` для ручных
  проверок WebRTC/IndexedDB в браузере.
- `serve_frontend_checks.py` — поднимает сервер Q.Sock для проверки браузерного
  клиента (`--dotnet` обязателен).
- `embedded_server_smoke.py`, `moodle_assets.py`, `moodle_real_setup.py` —
  специализированные проверки встраиваемого сервера и ресурсов Moodle.
