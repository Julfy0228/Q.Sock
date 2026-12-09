#!/usr/bin/env python3
"""Формирование HTML-отчёта по результатам проверок Q.Sock.

Читает TRX-файлы NUnit-прогонов (dotnet test --logger trx) и summary.json
скрипта run_checks.py, собирает единый HTML с числом пройденных, упавших и
пропущенных проверок, временем выполнения и причинами ошибок.

Запуск (обычно вызывается автоматически из run_checks.py):
    python Tests/generate_report.py --results-directory artifacts/verification/<id>
    python Tests/generate_report.py --results-directory <dir> --output <dir>/report.html
"""

import argparse
import datetime
import json
import sys
import xml.etree.ElementTree as ElementTree
from pathlib import Path

OUTCOMES = {
    "Passed": "Passed",
    "Failed": "Failed",
    "NotExecuted": "Skipped",
    "NotRunnable": "Skipped",
    "Skipped": "Skipped",
}


def strip_namespaces(element):
    """TRX использует пространство имен VisualStudio TeamTest — снимаем префиксы."""
    for item in element.iter():
        if isinstance(item.tag, str) and item.tag.startswith("{"):
            item.tag = item.tag.split("}", 1)[1]


def parse_trx(path):
    """Разбирает один TRX-файл; возвращает список результатов тестов."""
    document = ElementTree.parse(path)
    root = document.getroot()
    strip_namespaces(root)
    names = {}
    for unit in root.findall(".//TestDefinitions/UnitTest"):
        identifier = unit.get("id")
        method = unit.find("TestMethod")
        class_name = (method.get("className") if method is not None else "") or ""
        test_name = (method.get("name") if method is not None else "") or unit.get("name", "")
        names[identifier] = (class_name, test_name)

    results = []
    for result in root.findall(".//Results/UnitTestResult"):
        identifier = result.get("testId")
        class_name, test_name = names.get(identifier, ("", result.get("testName", "")))
        message = result.find("./Output/ErrorInfo/Message")
        stack = result.find("./Output/ErrorInfo/StackTrace")
        outcome = OUTCOMES.get(result.get("outcome"), result.get("outcome", "Unknown"))
        try:
            duration = datetime.timedelta()
            raw_duration = result.get("duration", "")
            if raw_duration:
                hours, minutes, seconds = raw_duration.split(":")
                seconds = float(seconds)
                duration = datetime.timedelta(
                    hours=int(hours), minutes=int(minutes), seconds=int(seconds),
                    microseconds=int((seconds - int(seconds)) * 1_000_000),
                )
        except (ValueError, IndexError):
            duration = datetime.timedelta()
        results.append({
            "className": class_name,
            "testName": test_name,
            "outcome": outcome,
            "duration": duration,
            "message": (message.text or "").strip() if message is not None else "",
            "stack": (stack.text or "").strip() if stack is not None else "",
        })
    run_name = root.find(".//TestRunConfiguration/name")
    return {
        "file": path.name,
        "project": path.stem,
        "computer": (root.get("runUser") or "").strip(),
        "started": root.findtext(".//Times/creation") or "",
        "finished": root.findtext(".//Times/finish") or "",
        "tests": results,
    }


def parse_summary(directory):
    path = Path(directory) / "summary.json"
    if not path.exists():
        return []
    return json.loads(path.read_text(encoding="utf-8"))


def html_escape(text):
    return (
        text.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")
        if isinstance(text, str) else str(text)
    )


def build_report(trx_files, summary, output_path):
    projects = [parse_trx(path) for path in trx_files]
    total = passed = failed = skipped = 0
    failures = []
    skipped_tests = []
    body_rows = []
    for project in projects:
        counts = {"Passed": 0, "Failed": 0, "Skipped": 0}
        for test in project["tests"]:
            counts[test["outcome"]] = counts.get(test["outcome"], 0) + 1
            if test["outcome"] == "Failed":
                failures.append((project["project"], test))
            elif test["outcome"] == "Skipped":
                skipped_tests.append((project["project"], test))
        total += len(project["tests"])
        passed += counts["Passed"]
        failed += counts["Failed"]
        skipped += counts["Skipped"]
        duration_seconds = sum((test["duration"].total_seconds() for test in project["tests"]), 0.0)
        body_rows.append(
            f"<tr><td>{html_escape(project['project'])}</td><td>{len(project['tests'])}</td>"
            f"<td>{counts['Passed']}</td><td>{counts['Failed']}</td><td>{counts['Skipped']}</td>"
            f"<td>{duration_seconds:.1f} с</td></tr>"
        )

    sections = []
    if failures:
        items = []
        for project_name, test in failures:
            items.append(
                "<div class='failure'><h3>" + html_escape(project_name) + " :: "
                + html_escape(test["className"]) + "." + html_escape(test["testName"]) + "</h3><pre>"
                + html_escape(test["message"]) + "\n" + html_escape(test["stack"]) + "</pre></div>"
            )
        sections.append("<h2>Причины ошибок</h2>" + "\n".join(items))
    if skipped_tests:
        items = [
            "<li>" + html_escape(project_name) + " :: " + html_escape(test["className"])
            + "." + html_escape(test["testName"]) + " — пропущен/не выполнен</li>"
            for project_name, test in skipped_tests
        ]
        sections.append(
            "<h2>Пропущенные проверки (не считаются пройденными)</h2><ul>" + "\n".join(items) + "</ul>"
        )
    if summary:
        rows = [
            "<tr><td>" + html_escape(entry["check"]) + "</td><td>"
            + ("выполнено" if entry["passed"] else f"код {entry['exitCode']}")
            + "</td></tr>"
            for entry in summary
        ]
        sections.append("<h2>Сквозные сценарии run_checks.py</h2><table><tr><th>Проверка</th><th>Результат</th></tr>"
                        + "\n".join(rows) + "</table>")

    html = f"""<!DOCTYPE html>
<html lang="ru"><head><meta charset="utf-8"><title>Отчёт о тестировании Q.Sock</title>
<style>
body {{ font-family: system-ui, sans-serif; margin: 2rem; color: #1f2430; }}
h1 {{ font-size: 1.4rem; }}
table {{ border-collapse: collapse; margin: 1rem 0; }}
th, td {{ border: 1px solid #c8ccd4; padding: 6px 12px; text-align: left; }}
th {{ background: #eef1f5; }}
.failure h3 {{ margin: 0.6rem 0 0.2rem; font-size: 1rem; color: #8a1c1c; }}
.failure pre {{ background: #f6e8e8; padding: 8px; overflow-x: auto; white-space: pre-wrap; }}
.kpi {{ font-size: 1.1rem; }}
.passed {{ color: #1a7f37; font-weight: 600; }} .failed {{ color: #8a1c1c; font-weight: 600; }}
</style></head><body>
<h1>Отчёт о тестировании Q.Sock (NUnit, TRX)</h1>
<p>Сформирован: {datetime.datetime.now().strftime('%d.%m.%Y %H:%M:%S')}</p>
<p class="kpi">Всего тестов: <b>{total}</b> · <span class="passed">пройдено {passed}</span> ·
<span class="failed">упало {failed}</span> · пропущено {skipped}</p>
<table><tr><th>Проект</th><th>Тестов</th><th>Пройдено</th><th>Упало</th><th>Пропущено</th><th>Время</th></tr>
{chr(10).join(body_rows)}
</table>
{chr(10).join(sections)}
</body></html>
"""
    Path(output_path).write_text(html, encoding="utf-8")
    print(f"Всего {total}: пройдено {passed}, упало {failed}, пропущено {skipped}.")
    print(f"HTML-отчёт: {output_path}")
    return failed == 0


def main():
    parser = argparse.ArgumentParser(description="HTML-отчёт по TRX и summary.json")
    parser.add_argument("--results-directory", required=True, help="Каталог с TRX и summary.json")
    parser.add_argument("--output", help="Файл HTML (по умолчанию <каталог>/report.html)")
    arguments = parser.parse_args()
    directory = Path(arguments.results_directory)
    trx_files = sorted(directory.glob("trx/*.trx")) or sorted(directory.glob("*.trx"))
    if not trx_files:
        print(f"TRX-файлы не найдены в {directory}.", file=sys.stderr)
        return 2
    output_path = Path(arguments.output) if arguments.output else directory / "report.html"
    failed = not build_report(trx_files, parse_summary(directory), output_path)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
