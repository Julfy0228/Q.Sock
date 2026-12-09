#!/usr/bin/env python3
"""Оркестратор нагрузочного испытания текстовых сообщений Q.Sock (ApiLoad).

Реальную нагрузку создаёт C#-генератор Tests/Load/ApiLoad/ApiLoad.csproj:
N пользователей одновременно подключены к SignalR (через MessengerClient),
суммарный темп отправки R сообщений/с, измеряются задержки HTTP и доставки
события получателю, первая порция истории, отключения и ошибки. Этот скрипт
собирает/запускает генератор и передаёт ему параметры.

Измеряемая «доставка» — время события SignalR у подключённого получателя,
а не время отображения в интерфейсе (см. примечание в выводе генератора).

Запуск (из корня Q.Sock, сервер должен быть поднят и настроен):

    python Tests/Load/ApiLoad/api_load.py --url http://127.0.0.1:5210
    python Tests/Load/ApiLoad/api_load.py --url http://127.0.0.1:5210 --users 50 \
        --rate 10 --duration 3600 --output artifacts/verification/api-load.json

Все аргументы после `--` передаются генератору без изменений, например:

    python Tests/Load/ApiLoad/api_load.py -- --probes 8 --rate-tolerance 0.02

Код возврата совпадает с кодом генератора: 0 — профиль достигнут,
1 — ошибки выполнения, 2 — профиль не достигнут.
"""

import argparse
import os
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[3]
GENERATOR = Path("Tests/Load/ApiLoad/ApiLoad.csproj")
if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")


def build(dotnet, no_build, configuration):
    binary = ROOT / "Tests/Load/ApiLoad/bin" / configuration / "net10.0/Q.Sock.Load.ApiLoad.dll"
    if no_build:
        if not binary.exists():
            raise SystemExit(
                f"Не найден {binary}. Соберите генератор: dotnet build {GENERATOR} -c {configuration} "
                "или уберите --no-build."
            )
        return binary
    print(f"Сборка генератора: {dotnet} build {GENERATOR} -c {configuration}")
    completed = subprocess.run(
        [dotnet, "build", str(GENERATOR), "-m:1", "-nr:false",
         "-p:MSBuildEnableWorkloadResolver=false", "-p:UseSharedCompilation=false",
         "-c", configuration],
        cwd=str(ROOT))
    if completed.returncode != 0:
        raise SystemExit(f"Сборка генератора провалилась (код {completed.returncode}).")
    return binary


def main():
    parser = argparse.ArgumentParser(description="Оркестратор ApiLoad (нагрузка текстовых сообщений)")
    parser.add_argument("--dotnet", default=os.environ.get("QSOCK_TEST_DOTNET", "dotnet"))
    parser.add_argument("--no-build", action="store_true")
    parser.add_argument("--url", default="http://127.0.0.1:5210", help="Адрес тестируемого сервера")
    parser.add_argument("--users", type=int, default=50, help="Пользователей (по ТЗ 50)")
    parser.add_argument("--rate", type=float, default=10, help="Сообщений/с (по ТЗ 10)")
    parser.add_argument("--duration", type=int, default=60, help="Длительность, с")
    parser.add_argument("--output", default=None, help="Путь JSON-отчёта генератора")
    parser.add_argument("--credentials", default=str(ROOT / "artifacts/verification/api-load-users.json"),
                        help="Файл тестовых аккаунтов (переиспользование между запусками)")
    parser.add_argument("--configuration", default=None,
                        help="Конфигурация сборки генератора (Debug/Release; иначе QSOCK_BUILD_CONFIGURATION, иначе Debug)")
    arguments, generator_extra = split_extra(parser.parse_known_args())
    configuration = arguments.configuration or os.environ.get("QSOCK_BUILD_CONFIGURATION", "Debug")
    binary = build(arguments.dotnet, arguments.no_build, configuration)
    command = [
        arguments.dotnet, str(binary),
        "--url", arguments.url,
        "--users", str(arguments.users),
        "--rate", str(arguments.rate),
        "--duration", str(arguments.duration),
        "--credentials", arguments.credentials,
    ]
    if arguments.output:
        command.extend(["--output", arguments.output])
    command.extend(generator_extra)
    print("Запуск генератора: " + " ".join(command))
    completed = subprocess.run(command, cwd=str(ROOT))
    if completed.returncode == 0:
        print("ИТОГ ApiLoad: ПРОЙДЕНО.")
    elif completed.returncode == 1:
        print("ИТОГ ApiLoad: ошибки выполнения (см. вывод выше).")
    elif completed.returncode == 2:
        print("ИТОГ ApiLoad: профиль не достигнут (см. НЕ ВЫПОЛНЕНО выше).")
    raise SystemExit(completed.returncode)


def split_extra(parsed):
    """Разделяет аргументы оркестратора и прозрачные аргументы генератора (после --)."""
    arguments, extra = parsed
    return arguments, extra


if __name__ == "__main__":
    main()
