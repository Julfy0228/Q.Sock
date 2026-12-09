import argparse
import hashlib
import hmac
import http.server
import json
import os
from pathlib import Path
import shutil
import socket
import subprocess
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.request
import urllib.parse
import uuid

ROOT = Path(__file__).resolve().parents[1]
SECRET = "test-connector-only-secret-at-least-32-characters"
TEST_PROJECTS = ["Core", "Plugins", "Server", "UI"]


def available_port():
    with socket.socket() as connection:
        connection.bind(("127.0.0.1", 0))
        return connection.getsockname()[1]


def run(arguments, environment=None, check=True, log=None):
    """Команда с журналом; возвращает код возврата, не прерывая сценарий при check=False."""
    try:
        completed = subprocess.run(
            arguments,
            cwd=ROOT,
            env=environment,
            check=False,
            timeout=600,
            capture_output=log is not None,
            text=True,
        )
    except FileNotFoundError:
        message = f"Инструмент не найден: {arguments[0]}"
        if log is not None:
            Path(log).write_text(message, encoding="utf-8")
        print(message)
        if check:
            raise
        return 127
    if log is not None:
        Path(log).write_text(
            (completed.stdout or "") + (completed.stderr or ""), encoding="utf-8", errors="replace"
        )
    if check and completed.returncode != 0:
        raise subprocess.CalledProcessError(completed.returncode, arguments)
    return completed.returncode


def build_arguments(dotnet, project, no_restore):
    return [dotnet, "build", project, "-m:1", "-nr:false",
            "-p:MSBuildEnableWorkloadResolver=false", "-p:UseSharedCompilation=false"] + (
        ["--no-restore"] if no_restore else []
    )


def start_server(dotnet, directory, module_directory, moodle_url=None):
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
        [dotnet, str(ROOT / "Q.Sock.Server/bin/Debug/net10.0/Q.Sock.Server.dll"),
         "--urls", f"http://127.0.0.1:{port}", "--contentRoot", str(directory), "--InstanceConfiguration="],
        cwd=directory,
        env=environment,
        stdout=log,
        stderr=subprocess.STDOUT,
        creationflags=subprocess.CREATE_NO_WINDOW if os.name == "nt" else 0,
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
        process.terminate()
        process.wait(timeout=10)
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
        expected = hmac.new(SECRET.encode(), timestamp.encode() + b"\n" + body, hashlib.sha256).hexdigest()
        valid = hmac.compare_digest(expected, self.headers.get("X-QSock-Signature", ""))
        try:
            data = json.loads(body)
            valid = valid and abs(time.time() - int(timestamp)) < 300
            valid = valid and self.path == "/local/qsock/api.php"
            valid = valid and data["action"] == "calendar" and bool(data["requestId"])
        except (ValueError, KeyError):
            valid = False
        if valid:
            self.records.append(data)
        self.respond(200 if valid else 403, {"ok": True} if valid else {"error": "invalid request"})

    def log_message(self, *arguments):
        pass


def run_nunit(dotnet, project, output, environment, no_build, summary):
    """Запуск NUnit-проекта через dotnet test с экспортом TRX; падения фиксируются, но не прерывают сценарий."""
    trx_directory = output / "trx"
    trx_directory.mkdir(parents=True, exist_ok=True)
    arguments = [dotnet, "test", f"Tests/{project}", "--nologo", "--no-build",
                 "--logger", f"trx;LogFileName={project}.trx",
                 "--results-directory", str(trx_directory)]
    code = run(arguments, environment=environment, check=False,
               log=output / f"{project}.log")
    summary.append((f"dotnet test Tests/{project}", code))
    return code


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--no-build", action="store_true")
    parser.add_argument("--no-restore", action="store_true")
    parser.add_argument("--unit-only", action="store_true")
    parser.add_argument("--node", default="node")
    parser.add_argument("--php", default="php")
    parser.add_argument("--no-report", action="store_true", help="Не вызывать generate_report.py в конце")
    arguments = parser.parse_args()
    dotnet = str(Path(arguments.dotnet).resolve()) if Path(arguments.dotnet).exists() else arguments.dotnet
    output = ROOT / "artifacts/verification" / uuid.uuid4().hex[:12]
    output.mkdir(parents=True)
    summary = []
    if not arguments.no_build:
        projects = ["Q.Sock.Plugins.Moodle", "Tests/Core", "Tests/Plugins", "Tests/Server", "Tests/UI"]
        if not arguments.unit_only:
            projects.append("Q.Sock.Server.Plugins.Moodle")
            projects.extend(["Tools/ModulePack", "Tests/Signaling", "Q.Sock.Server", "Tests/Load/MediaLoad/MediaLoad.csproj"])
        for project in projects:
            run(build_arguments(dotnet, project, arguments.no_restore), check=True)
    environment = dict(os.environ, QSOCK_UI_CAPTURE_DIR=str(output / "icons"))
    run_nunit(dotnet, "Core", output, environment, arguments.no_build, summary)
    run_nunit(dotnet, "Plugins", output, environment, arguments.no_build, summary)
    run_nunit(dotnet, "Server", output, environment, arguments.no_build, summary)
    run_nunit(dotnet, "UI", output, environment, arguments.no_build, summary)

    browser_tests = sorted((ROOT / "Tests/Browser").glob("*.test.mjs"))
    code = run([arguments.node, "--test", *map(str, browser_tests)], check=False,
               log=output / "browser.log")
    summary.append(("node --test Tests/Browser", code))
    code = run([arguments.php, "Tests/Moodle/checks.php"], check=False,
               log=output / "moodle-php.log")
    summary.append(("php Tests/Moodle/checks.php", code))
    if arguments.unit_only:
        finish(output, summary, arguments)
        return

    modules = output / "client-modules"
    run([
        dotnet, "Tools/ModulePack/bin/Debug/net10.0/Q.Sock.Tools.ModulePack.dll",
        str(ROOT / "Q.Sock.Plugins.Moodle/bin/Debug/net10.0/Q.Sock.Plugins.Moodle.dll"),
        str(modules), str(output / "publisher.pem"),
    ])
    server_module = output / "server-plugins/moodle"
    server_module.mkdir(parents=True)
    for name in ("Q.Sock.Server.Plugins.Moodle.dll", "Q.Sock.Server.Plugins.Moodle.deps.json"):
        shutil.copy2(ROOT / "Q.Sock.Server.Plugins.Moodle/bin/Debug/net10.0" / name, server_module / name)
    fixture = http.server.ThreadingHTTPServer(("127.0.0.1", 0), MoodleHttpFixture)
    threading.Thread(target=fixture.serve_forever, daemon=True).start()
    servers = []
    try:
        base = start_server(dotnet, output / "base", modules)
        servers.append(base)
        moodle = start_server(dotnet, output / "moodle", modules, f"http://127.0.0.1:{fixture.server_port}")
        servers.append(moodle)
        environment = dict(os.environ, QSOCK_TEST_URL=base[2], QSOCK_MOODLE_TEST_URL=moodle[2], QSOCK_EXPECT_CLIENT_MODULES="1", QSOCK_MOODLE_HTTP_FIXTURE="1", QSOCK_TEST_DOTNET=dotnet)
        code = run([sys.executable, "Tests/api_smoke.py"], environment=environment, check=False, log=output / "api_smoke.log")
        summary.append(("python Tests/api_smoke.py", code))
        code = run([sys.executable, "Tests/moodle_smoke.py"], environment=environment, check=False, log=output / "moodle_smoke.log")
        summary.append(("python Tests/moodle_smoke.py (включая CourseAudience через JSON-файл)", code))
        run_nunit(dotnet, "Signaling", output, dict(os.environ, QSOCK_TEST_URL=base[2]), arguments.no_build, summary)
        deadline = time.monotonic() + 30
        while not MoodleHttpFixture.records and time.monotonic() < deadline:
            time.sleep(0.2)
        if not MoodleHttpFixture.records:
            raise AssertionError("The server did not publish the lesson to the calendar fixture")
        (output / "calendar.json").write_text(json.dumps(MoodleHttpFixture.records, ensure_ascii=False, indent=2), encoding="utf-8")
        print(f"PASS: complete protocol suite and signed calendar callback. Logs: {output}")
    finally:
        for process, log, _ in servers:
            process.terminate()
            process.wait(timeout=10)
            log.close()
        fixture.shutdown()
        fixture.server_close()
    finish(output, summary, arguments)


def finish(output, summary, arguments):
    (output / "summary.json").write_text(
        json.dumps(
            [{"check": check, "exitCode": code, "passed": code == 0} for check, code in summary],
            ensure_ascii=False,
            indent=2,
        ),
        encoding="utf-8",
    )
    failed = [check for check, code in summary if code != 0]
    print()
    for check, code in summary:
        print(("PASS" if code == 0 else f"FAIL({code})"), check)
    if failed:
        print(f"\nПровалено проверок: {len(failed)} из {len(summary)}. Полные результаты и TRX: {output}")
    if not arguments.no_report:
        report = run(
            [sys.executable, "Tests/generate_report.py", "--results-directory", str(output)],
            check=False,
        )
        if report == 0:
            print(f"HTML-отчёт: {output / 'report.html'}")
    if failed:
        raise SystemExit(1)


if __name__ == "__main__":
    main()
