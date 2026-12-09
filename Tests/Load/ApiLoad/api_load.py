#!/usr/bin/env python3
"""Нагрузочное испытание REST API Q.Sock.

Предлагаемый сценарий по ТЗ: 50 пользователей и суммарно 10 сообщений в секунду.
Измеряет задержки p50/p95/p99, фактическую пропускную способность и ошибки.

Зависимостей вне стандартной библиотеки нет. Пример запуска из корня Q.Sock
после сборки и запуска сервера (см. Tests/README.md):

    python Tests/Load/ApiLoad/api_load.py --url http://127.0.0.1:5210
    python Tests/Load/ApiLoad/api_load.py --url http://127.0.0.1:5210 --users 50 --rate 10 --duration 120 --output api-load.json

Код возврата: 0 — норма, 1 — были ошибочные запросы, 2 — p95 выше 2000 мс.
"""

import argparse
import json
import math
import random
import statistics
import sys
import threading
import time
import urllib.error
import urllib.request
import uuid


class Latencies:
    def __init__(self):
        self.lock = threading.Lock()
        self.samples = []
        self.errors = 0
        self.started = time.monotonic()

    def record(self, seconds, ok):
        with self.lock:
            if ok:
                self.samples.append(seconds)
            else:
                self.errors += 1

    def summary(self):
        with self.lock:
            samples = sorted(self.samples)
            errors = self.errors
        total = len(samples) + errors
        elapsed = time.monotonic() - self.started

        def percentile(part):
            if not samples:
                return None
            index = min(len(samples) - 1, max(0, math.ceil(part * len(samples)) - 1))
            return round(samples[index] * 1000, 2)

        return {
            "requestsTotal": total,
            "succeeded": len(samples),
            "failed": errors,
            "actualDurationSeconds": round(elapsed, 2),
            "achievedMessagesPerSecond": round(len(samples) / elapsed, 3) if elapsed else None,
            "latencyP50Ms": percentile(0.50),
            "latencyP95Ms": percentile(0.95),
            "latencyP99Ms": percentile(0.99),
            "latencyMeanMs": round(statistics.fmean(samples) * 1000, 2) if samples else None,
            "latencyMaxMs": round(samples[-1] * 1000, 2) if samples else None,
        }


def request(base, path, method="GET", data=None, token=None):
    headers = {}
    if token:
        headers["Authorization"] = "Bearer " + token
    body = None
    if data is not None:
        body = json.dumps(data).encode()
        headers["Content-Type"] = "application/json"
    operation = urllib.request.Request(base.rstrip("/") + path, data=body, method=method, headers=headers)
    with urllib.request.urlopen(operation, timeout=15) as response:
        payload = response.read()
        if payload and "json" in response.headers.get("Content-Type", ""):
            return json.loads(payload)
        return payload


def create_user(base):
    username = "load-" + uuid.uuid4().hex[:9]
    auth = request(base, "/api/auth/register", "POST", {
        "userName": username,
        "password": "Load-Password-49",
        "deviceId": uuid.uuid4().hex,
        "deviceName": "ApiLoad tool",
    })
    return auth["accessToken"], request(base, "/api/me", token=auth["accessToken"])["id"]


def run(arguments):
    base = arguments.url
    latencies = Latencies()
    print(f"Регистрация {arguments.users} пользователей...")
    tokens = []
    user_ids = []
    for _ in range(arguments.users):
        token, user_id = create_user(base)
        tokens.append(token)
        user_ids.append(user_id)
    chat = request(base, "/api/chats", "POST", {
        "name": "ApiLoad chat",
        "type": "group",
        "userIds": user_ids[1:],
    }, token=tokens[0])["id"]
    print(f"Аудитория готова: групповой чат {chat}, {len(user_ids)} участников.")

    interval_per_user = arguments.users / arguments.rate
    deadline = time.monotonic() + arguments.duration

    def worker(token):
        while time.monotonic() < deadline:
            started = time.monotonic()
            ok = True
            try:
                request(base, f"/api/chats/{chat}/messages", "POST", {
                    "text": "нагрузочное сообщение " + uuid.uuid4().hex[:8],
                    "clientOperationId": str(uuid.uuid4()),
                }, token=token)
            except (urllib.error.URLError, urllib.error.HTTPError, TimeoutError, OSError):
                ok = False
            latencies.record(time.monotonic() - started, ok)
            time.sleep(max(0.0, interval_per_user - random.uniform(0, 0.05)))

    print(f"Запуск: {arguments.users} пользователей, цель {arguments.rate} сообщений/с, {arguments.duration} c.")
    threads = [threading.Thread(target=worker, args=(token,), daemon=True) for token in tokens]
    for thread in threads:
        thread.start()
    for thread in threads:
        while thread.is_alive():
            thread.join(timeout=1.0)

    summary = latencies.summary()
    summary["parameters"] = {
        "url": base,
        "users": arguments.users,
        "targetMessagesPerSecond": arguments.rate,
        "durationSeconds": arguments.duration,
    }
    print(json.dumps(summary, ensure_ascii=False, indent=2))
    if arguments.output:
        with open(arguments.output, "w", encoding="utf-8") as report:
            json.dump(summary, report, ensure_ascii=False, indent=2)
        print(f"Отчёт сохранён: {arguments.output}")
    if summary["failed"]:
        print("ПРОВАЛ: часть запросов завершилась ошибками.", file=sys.stderr)
        return 1
    if summary["latencyP95Ms"] is not None and summary["latencyP95Ms"] > 2000:
        print("ПРОВАЛ: p95 превышает 2000 мс.", file=sys.stderr)
        return 2
    print("ПРОЙДЕНО: нагрузка REST API выдержана в рамках критериев.")
    return 0


def main():
    parser = argparse.ArgumentParser(description="Нагрузочное испытание REST API Q.Sock")
    parser.add_argument("--url", default="http://127.0.0.1:5210", help="Адрес тестируемого сервера")
    parser.add_argument("--users", type=int, default=50, help="Число виртуальных пользователей (по ТЗ 50)")
    parser.add_argument("--rate", type=float, default=10, help="Суммарная цель сообщений в секунду (по ТЗ 10)")
    parser.add_argument("--duration", type=int, default=60, help="Длительность в секундах")
    parser.add_argument("--output", help="Путь JSON-отчёта")
    arguments = parser.parse_args()
    sys.exit(run(arguments))


if __name__ == "__main__":
    main()
