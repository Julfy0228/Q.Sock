#!/usr/bin/env python3
"""Оркестратор проверки Q.Sock без HTML-отчётности.

Последовательно выполняет сборку, NUnit-проекты (dotnet test с TRX), браузерные
проверки Node.js, PHP-проверки Moodle и сквозные сценарии на живом стенде
(REST, Moodle, Signaling, подписанный обратный вызов календаря).

Вывод каждого этапа транслируется в консоль в реальном времени и одновременно
пишется в журнал этапа (artifacts/verification/<id>/<этап>.log). Итог — сводная
таблица этапов с фактическими числами NUnit-проверок и ненулевой код возврата
при любых провалах, таймаутах или пропущенных обязательных инструментах.

Параметры:
  --unit-only            только Core/Plugins/Server/UI + Node + PHP
                         (внимание: Core/Plugins/UI содержат и компонентные/UI-проверки)
  --no-build             не собирать проекты (сборки должны быть готовы)
  --no-restore           собирать без восстановления пакетов
  --dotnet PATH          путь к dotnet (по умолчанию из PATH)
  --node PATH            путь к node (по умолчанию из PATH)
  --php PATH             путь к php (по умолчанию из PATH)
  --configuration NAME   конфигурация сборки: Debug или Release (по умолчанию Debug)
  --timeout SEC          таймаут одного этапа в секундах (по умолчанию 600)

Коды возврата: 0 — все обязательные этапы пройдены; 1 — есть FAIL/NOT RUN.
Отсутствие интерпретатора (node/php/dotnet) помечается NOT RUN и успехом не считается.
"""

import argparse
import hashlib
import hmac
import http.server
import json
import os
from pathlib import Path
import re
import shutil
import signal
import socket
import subprocess
import sys
import threading
import time
import urllib.error
import urllib.request
import urllib.parse
import uuid

ROOT = Path(__file__).resolve().parents[1]
SECRET = "test-connector-only-secret-at-least-32-characters"

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

NUNIT_SUMMARY = re.compile(
    r"(Passed|Failed)!\s*-\s*Failed:\s*(\d+),\s*Passed:\s*(\d+),\s*Skipped:\s*(\d+),\s*Total:\s*(\d+)"
)
NUNIT_EMPTY = re.compile(r"(no test matches|No tests found|No tests were found)", re.IGNORECASE)


class RunResult:
    """Результат этапа: код возврата, строки вывода, признак таймаута, длительность."""

    def __init__(self, code, lines, timed_out=False, seconds=0.0):
        self.code = code
        self.lines = lines
        self.timed_out = timed_out
        self.seconds = seconds

    @property
    def missing_tool(self):
        return self.code == 127

    def nunit_counts(self):
        """Числа NUnit: (total, passed, failed, skipped) либо None, если сводки нет."""
        for line in reversed(self.lines):
            match = NUNIT_SUMMARY.search(line)
            if match:
                _, failed, passed, skipped, total = match.groups()
                return int(total), int(passed), int(failed), int(skipped)
        if any(NUNIT_EMPTY.search(line) for line in self.lines):
            return 0, 0, 0, 0
        return None


def child_environment(overrides=None):
    """Окружение дочерних процессов: UTF-8 и без телеметрии dotnet."""
    environment = dict(os.environ)
    environment.update({
        "PYTHONIOENCODING": "utf-8",
        "PYTHONUTF8": "1",
        "DOTNET_CLI_TELEMETRY_OPTOUT": "1",
        "DOTNET_NOLOGO": "1",
    })
    environment.update(overrides or {})
    return environment


def kill_process_tree(process):
    """Завершение дерева процессов; посторонние процессы не затрагиваются."""
    if process.poll() is not None:
        return
    if os.name == "nt":
        subprocess.run(
            ["taskkill", "/T", "/F", "/PID", str(process.pid)],
            capture_output=True,
            check=False,
        )
    else:
        try:
            os.killpg(os.getpgid(process.pid), signal.SIGKILL)
        except (ProcessLookupError, PermissionError, OSError):
            try:
                process.kill()
            except OSError:
                pass


def run(arguments, environment=None, timeout=600, log=None, check=False, cwd=ROOT):
    """Потоковый запуск команды с одновременным выводом в консоль и журнал.

    Печатает вывод построчно по мере появления (stdout и stderr не теряются),
    одновременно пишет журнал этапа. При таймауте дерево процессов завершается
    принудительно, код возврата — 124. Отсутствие исполняемого файла даёт 127.
    Возвращает RunResult.
    """
    log_handle = Path(log).open("w", encoding="utf-8") if log is not None else None
    creationflags = subprocess.CREATE_NEW_PROCESS_GROUP if os.name == "nt" else 0
    lines = []
    print("$ " + " ".join(map(str, arguments)), flush=True)
    try:
        try:
            process = subprocess.Popen(
                [str(argument) for argument in arguments],
                cwd=str(cwd),
                env=environment,
                stdin=subprocess.DEVNULL,
                stdout=subprocess.PIPE,
                stderr=subprocess.PIPE,
                creationflags=creationflags,
                start_new_session=(os.name != "nt"),
            )
        except FileNotFoundError:
            message = f"Инструмент не найден: {arguments[0]}"
            print(message, flush=True)
            if log_handle:
                log_handle.write(message + "\n")
            return RunResult(127, [message])

        def pump(stream):
            for raw in iter(stream.readline, b""):
                text = raw.decode("utf-8", "replace").rstrip("\r\n")
                print(text, flush=True)
                if log_handle:
                    log_handle.write(text + "\n")
                    log_handle.flush()
                lines.append(text)
            stream.close()

        readers = [threading.Thread(target=pump, args=(stream,), daemon=True)
                   for stream in (process.stdout, process.stderr)]
        for reader in readers:
            reader.start()
        timed_out = False
        started = time.monotonic()
        deadline = started + timeout
        code = None
        while code is None:
            code = process.poll()
            if code is not None:
                break
            if time.monotonic() > deadline:
                timed_out = True
                kill_process_tree(process)
                note = f"ТАЙМАУТ ЭТАПА {timeout} c: процесс {arguments[0]} остановлен принудительно."
                print(note, flush=True)
                lines.append(note)
                if log_handle:
                    log_handle.write(note + "\n")
                code = 124
                break
            time.sleep(0.05)
        for reader in readers:
            reader.join(timeout=5)
        try:
            process.wait(timeout=10)
        except subprocess.TimeoutExpired:
            kill_process_tree(process)
        result = RunResult(code if code is not None else -1, lines, timed_out,
                           time.monotonic() - started)
        if check and result.code != 0:
            raise subprocess.CalledProcessError(result.code, list(map(str, arguments)))
        return result
    finally:
        if log_handle:
            log_handle.close()


def build_arguments(dotnet, project, no_restore, configuration):
    return [dotnet, "build", project, "-m:1", "-nr:false",
            "-p:MSBuildEnableWorkloadResolver=false", "-p:UseSharedCompilation=false",
            "-c", configuration] + (["--no-restore"] if no_restore else [])


def binary_path(project, configuration):
    """Путь к собранным бинарникам проекта в выбранной конфигурации."""
    return ROOT / project / "bin" / configuration / "net10.0"


def available_port():
    with socket.socket() as connection:
        connection.bind(("127.0.0.1", 0))
        return connection.getsockname()[1]


def start_server(dotnet, configuration, directory, module_directory, moodle_url=None):
    """Изолированный тестовый сервер Q.Sock во временной папке с отдельной БД."""
    server_dll = binary_path("Q.Sock.Server", configuration) / "Q.Sock.Server.dll"
    if not server_dll.exists():
        raise FileNotFoundError(
            f"Не найден {server_dll}. Соберите сервер: dotnet build Q.Sock.Server -c {configuration}"
        )
    port = available_port()
    environment = dict(os.environ)
    environment.update({
        "ASPNETCORE_ENVIRONMENT": "Production",
        "DOTNET_ENVIRONMENT": "Production",
        "ConnectionStrings__ChatDatabase": f"Data Source={directory / 'chat.db'}",
        "State__Directory": str(directory / "state"),
        "Logging__LogLevel__Default": "Error",
        "Moodle__Enabled": "true" if moodle_url else "false",
        "ClientPlugins__Directory": str(module_directory),
        "ServerPlugins__Directory": str(module_directory.parent / ("server-plugins" if moodle_url else "empty-server-plugins")),
    })
    if moodle_url:
        environment["Moodle__IdentityAuthority"] = "department"
        for index, name in enumerate(("department", "cdo")):
            prefix = f"Moodle__Connections__{index}__"
            environment.update({
                prefix + "Id": name,
                prefix + "Provider": "university",
                prefix + "BaseUrl": moodle_url,
                prefix + "Secret": SECRET,
            })
    directory.mkdir(parents=True)
    shutil.copy2(ROOT / "Q.Sock.Server/appsettings.json", directory)
    log = (directory / "server.log").open("w", encoding="utf-8")
    process = subprocess.Popen(
        [dotnet, str(server_dll),
         "--urls", f"http://127.0.0.1:{port}", "--contentRoot", str(directory), "--InstanceConfiguration="],
        cwd=directory,
        env=environment,
        stdout=log,
        stderr=subprocess.STDOUT,
        creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0,
        start_new_session=(os.name != "nt"),
    )
    url = f"http://127.0.0.1:{port}"
    try:
        for _ in range(100):
            if process.poll() is not None:
                raise RuntimeError(f"Test server stopped; see {directory / 'server.log'}")
            try:
                with urllib.request.urlopen(url + "/health", timeout=1):
                    return process, log, url
            except (urllib.error.URLError, TimeoutError):
                time.sleep(0.2)
        raise TimeoutError("Test server startup timed out")
    except BaseException:
        kill_process_tree(process)
        try:
            process.wait(timeout=10)
        except subprocess.TimeoutExpired:
            pass
        log.close()
        raise


class MoodleHttpFixture(http.server.BaseHTTPRequestHandler):
    records = []
    tokens = {}

    def respond(self, status, data):
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.end_headers()
        self.wfile.write(json.dumps(data).encode())

    def do_POST(self):
        body = self.rfile.read(int(self.headers.get("Content-Length", 0)))
        if self.path == "/login/token.php":
            fields = urllib.parse.parse_qs(body.decode())
            username = fields.get("username", [""])[0]
            if fields.get("password") != ["Moodle-fixture-password49"] or fields.get("service") != ["qsock"] or username not in ("fixture-login", "fixture-suspended"):
                self.respond(200, {"error": "invalidlogin"})
                return
            token = uuid.uuid4().hex
            self.tokens[token] = username
            self.respond(200, {"token": token})
            return
        if self.path == "/webservice/rest/server.php":
            fields = urllib.parse.parse_qs(body.decode())
            username = self.tokens.get(fields.get("wstoken", [""])[0])
            if username is None or fields.get("wsfunction") != ["local_qsock_identity"]:
                self.respond(200, {"exception": "invalid_parameter_exception"})
                return
            self.respond(200, {
                "subject": username, "userName": username, "displayName": "University login fixture",
                "isAdmin": False, "isStudent": True, "suspended": username == "fixture-suspended",
            })
            return
        timestamp = self.headers.get("X-QSock-Time", "")
        expected = hmac.new(
            SECRET.encode(), timestamp.encode() + b"\n" + body, hashlib.sha256
        ).hexdigest()
        valid = hmac.compare_digest(expected, self.headers.get("X-QSock-Signature", ""))
        try:
            data = json.loads(body)
            valid = valid and abs(time.time() - int(timestamp)) < 300
            valid = valid and self.path == "/local/qsock/api.php"
            valid = valid and data["action"] == "calendar" and bool(data["requestId"])
        except (ValueError, KeyError):
            valid = False
        if valid:
            MoodleHttpFixture.records.append(data)
        self.respond(200 if valid else 403, {"ok": True} if valid else {"error": "invalid request"})

    def log_message(self, *arguments):
        pass


class Stage:
    """Один этап проверки: итог, длительность, числа NUnit-проверок, журнал."""

    def __init__(self, name):
        self.name = name
        self.status = "NOT RUN"
        self.code = None
        self.seconds = None
        self.tests = None  # (total, passed, failed, skipped)
        self.note = ""
        self.log = None

    def finish(self, result, log=None):
        self.code = result.code
        self.seconds = result.seconds
        self.log = str(log) if log is not None else None
        counts = result.nunit_counts()
        if counts is not None:
            total, passed, failed, skipped = counts
            self.tests = (total, passed, failed, skipped)
            if total == 0:
                # Ноль обнаруженных тестов — ложный PASS исключается.
                self.status = "FAIL"
                self.note = "NUnit-проверки не обнаружены (Total = 0)"
                return
        if result.timed_out:
            self.status = "FAIL"
            self.note = self.note or "таймаут этапа"
        elif result.code == 127:
            self.status = "NOT RUN"
            self.note = (result.lines[0] if result.lines else "инструмент не найден")
        elif result.code == 0:
            self.status = "PASS"
        else:
            self.status = "FAIL"
            self.note = f"код возврата {result.code}"

    def row(self):
        tests = ""
        if self.tests:
            total, passed, failed, skipped = self.tests
            tests = f"{passed}/{failed}/{skipped} из {total}"
        seconds = f"{self.seconds:.1f} c" if self.seconds is not None else ""
        return tests, seconds


def stage_command(name, arguments, environment, output, timeout):
    """Выполнить этап: потоковый вывод, журнал, разбор итога NUnit."""
    log = output / (name.replace(" ", "_").replace("/", "_").replace(":", "") + ".log")
    result = run(arguments, environment=environment, timeout=timeout, log=log)
    stage = Stage(name)
    stage.finish(result, log=log)
    return stage, result


def run_nunit_stage(dotnet, project, environment, output, timeout, configuration):
    """dotnet test Tests/<project> c TRX, потоковым выводом и разбором чисел."""
    trx_directory = output / "trx"
    trx_directory.mkdir(parents=True, exist_ok=True)
    command = [dotnet, "test", f"Tests/{project}", "--nologo", "--no-build", "-c", configuration,
               "--logger", f"trx;LogFileName={project}.trx",
               "--results-directory", str(trx_directory)]
    return stage_command(f"dotnet test Tests/{project}", command, environment, output, timeout)


def main():
    parser = argparse.ArgumentParser(description="Оркестратор проверки Q.Sock")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--no-build", action="store_true")
    parser.add_argument("--no-restore", action="store_true")
    parser.add_argument("--unit-only", action="store_true")
    parser.add_argument("--node", default="node")
    parser.add_argument("--php", default="php")
    parser.add_argument("--configuration", default="Debug", choices=["Debug", "Release"])
    parser.add_argument("--timeout", type=int, default=600)
    arguments = parser.parse_args()
    dotnet = str(Path(arguments.dotnet).resolve()) if Path(arguments.dotnet).exists() else arguments.dotnet
    configuration = arguments.configuration
    output = ROOT / "artifacts/verification" / uuid.uuid4().hex[:12]
    output.mkdir(parents=True)
    stages = []
    print(f"Проверка Q.Sock, конфигурация {configuration}. Журналы и TRX: {output}")

    if not arguments.no_build:
        projects = ["Q.Sock.Plugins.Moodle", "Tests/Core", "Tests/Plugins", "Tests/Server", "Tests/UI"]
        if not arguments.unit_only:
            projects.append("Q.Sock.Server.Plugins.Moodle")
            projects.extend(["Tools/ModulePack", "Tests/Signaling", "Q.Sock.Server", "Tests/Load/MediaLoad/MediaLoad.csproj"])
        for project in projects:
            log = output / ("build_" + project.replace("/", "_").replace(".", "") + ".log")
            result = run(
                build_arguments(dotnet, project, arguments.no_restore, configuration),
                environment=child_environment(), timeout=arguments.timeout, log=log)
            stage = Stage(f"dotnet build {project}")
            stage.finish(result, log=log)
            stages.append(stage)
            if stage.status != "PASS":
                finish(output, stages)
                return

    environment = dict(child_environment(), QSOCK_UI_CAPTURE_DIR=str(output / "icons"),
                       QSOCK_BUILD_CONFIGURATION=configuration)
    for project in ("Core", "Plugins", "Server", "UI"):
        stage, _ = run_nunit_stage(dotnet, project, environment, output, arguments.timeout, configuration)
        stages.append(stage)

    browser_tests = sorted((ROOT / "Tests/Browser").glob("*.test.mjs"))
    if browser_tests:
        stage, _ = stage_command(
            "node --test Tests/Browser",
            [arguments.node, "--test", *map(str, browser_tests)], environment, output, arguments.timeout)
    else:
        stage = Stage("node --test Tests/Browser")
        stage.note = "файлы *.test.mjs не найдены"
    stages.append(stage)

    stage, _ = stage_command(
        "php Tests/Moodle/checks.php",
        [arguments.php, "Tests/Moodle/checks.php"], environment, output, arguments.timeout)
    stages.append(stage)

    if arguments.unit_only:
        finish(output, stages)
        return

    # Живой стенд: подпись модулей, два изолированных сервера, REST, Moodle, Signaling, календарь.
    module_pack = binary_path("Tools/ModulePack", configuration) / "Q.Sock.Tools.ModulePack.dll"
    moodle_plugin = binary_path("Q.Sock.Plugins.Moodle", configuration) / "Q.Sock.Plugins.Moodle.dll"
    modules = output / "client-modules"
    missing = [source for source in (module_pack, moodle_plugin) if not source.exists()]
    if missing:
        for path in missing:
            failure = Stage("ModulePack (подпись клиентских модулей)")
            failure.status, failure.note = "NOT RUN", f"не найден {path} (соберите проект в {configuration})"
            stages.append(failure)
        finish(output, stages)
        return
    stage, _ = stage_command(
        "ModulePack (подпись клиентских модулей)",
        [dotnet, str(module_pack), str(moodle_plugin), str(modules), str(output / "publisher.pem")],
        child_environment(), output, arguments.timeout)
    stages.append(stage)
    if stage.status != "PASS":
        finish(output, stages)
        return

    server_module = output / "server-plugins/moodle"
    server_module.mkdir(parents=True)
    server_plugin = binary_path("Q.Sock.Server.Plugins.Moodle", configuration)
    for name in ("Q.Sock.Server.Plugins.Moodle.dll", "Q.Sock.Server.Plugins.Moodle.deps.json"):
        shutil.copy2(server_plugin / name, server_module / name)
    fixture = http.server.ThreadingHTTPServer(("127.0.0.1", 0), MoodleHttpFixture)
    threading.Thread(target=fixture.serve_forever, daemon=True).start()
    servers = []
    try:
        base = start_server(dotnet, configuration, output / "base", modules)
        servers.append(base)
        moodle = start_server(dotnet, configuration, output / "moodle", modules, f"http://127.0.0.1:{fixture.server_port}")
        servers.append(moodle)
        environment = dict(child_environment(), QSOCK_TEST_URL=base[2], QSOCK_MOODLE_TEST_URL=moodle[2],
                           QSOCK_EXPECT_CLIENT_MODULES="1", QSOCK_MOODLE_HTTP_FIXTURE="1",
                           QSOCK_TEST_DOTNET=dotnet, QSOCK_TRX_DIRECTORY=str(output / "trx"),
                           QSOCK_TEST_CONFIGURATION=configuration)
        stage, _ = stage_command(
            "python Tests/api_smoke.py",
            [sys.executable, "Tests/api_smoke.py"], environment, output, arguments.timeout)
        stages.append(stage)
        stage, _ = stage_command(
            "python Tests/moodle_smoke.py (включая CourseAudience через JSON-файл)",
            [sys.executable, "Tests/moodle_smoke.py"], environment, output, max(arguments.timeout, 300))
        stages.append(stage)
        stage, _ = run_nunit_stage(dotnet, "Signaling", environment, output, arguments.timeout, configuration)
        stages.append(stage)

        calendar_stage = Stage("calendar callback (подписанный обратный вызов Moodle)")
        calendar_started = time.monotonic()
        deadline = time.monotonic() + 30
        while not MoodleHttpFixture.records and time.monotonic() < deadline:
            time.sleep(0.2)
        calendar_stage.seconds = time.monotonic() - calendar_started
        if MoodleHttpFixture.records:
            calendar_stage.status = "PASS"
            (output / "calendar.json").write_text(
                json.dumps(MoodleHttpFixture.records, ensure_ascii=False, indent=2), encoding="utf-8")
        else:
            calendar_stage.status = "FAIL"
            calendar_stage.note = "сервер не отправил подписанный обратный вызов календаря за 30 c"
        stages.append(calendar_stage)
    except Exception as error:
        # Ошибки запуска стенда попадают в сводку, а не прерывают её печать.
        failure = Stage("стенд живого сервера")
        failure.status = "FAIL"
        failure.note = f"ошибка запуска стенда: {type(error).__name__}: {error}"
        stages.append(failure)
    finally:
        for process, log, _ in servers:
            process.terminate()
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                kill_process_tree(process)
            log.close()
        fixture.shutdown()
        fixture.server_close()
    finish(output, stages)


def finish(output, stages):
    """Сводная таблица, summary.json и итоговый код возврата."""
    (output / "summary.json").write_text(
        json.dumps(
            [
                {
                    "stage": stage.name,
                    "status": stage.status,
                    "exitCode": stage.code,
                    "seconds": round(stage.seconds, 1) if stage.seconds is not None else None,
                    "tests": dict(zip(("total", "passed", "failed", "skipped"), stage.tests)) if stage.tests else None,
                    "note": stage.note,
                    "log": stage.log,
                }
                for stage in stages
            ],
            ensure_ascii=False,
            indent=2,
        ),
        encoding="utf-8",
    )
    print()
    print("=" * 84)
    print("СВОДКА ПРОГОНА Q.SOCK".center(84))
    print("=" * 84)
    name_width = max([len(stage.name) for stage in stages] + [4])
    for stage in stages:
        tests, seconds = stage.row()
        note = f" — {stage.note}" if stage.note else ""
        print(f"{stage.name:<{name_width}}  {stage.status:<7}  {tests or '—':<18}  {seconds or '—':<8}{note}")
    counts = {}
    for stage in stages:
        counts[stage.status] = counts.get(stage.status, 0) + 1
    print("-" * 84)
    print("Итог по этапам: " + ", ".join(f"{status}: {count}" for status, count in sorted(counts.items())))
    print(f"Журналы этапов и TRX: {output}")
    print(f"Сводка (JSON): {output / 'summary.json'}")
    failed = [stage for stage in stages if stage.status != "PASS"]
    if failed:
        print(f"ПОЛНЫЙ ПРОГОН НЕ ПРОЙДЕН: {len(failed)} этап(ов) со статусом FAIL/NOT RUN.")
        raise SystemExit(1)
    print("ПОЛНЫЙ ПРОГОН ПРОЙДЕН: все обязательные этапы завершились успешно.")
    raise SystemExit(0)


if __name__ == "__main__":
    main()
