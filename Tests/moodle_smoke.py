import hashlib
import hmac
import json
import os
import re
import sqlite3
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
import uuid
from datetime import datetime, timedelta, timezone


SERVER = os.environ.get("QSOCK_MOODLE_TEST_URL", "http://127.0.0.1:5211")
SECRET = "test-connector-only-secret-at-least-32-characters"
SEQUENCE = 0


def request(path, method="GET", data=None, token=None, expected=200, headers=None):
    request_headers = dict(headers or {})
    if token:
        request_headers["Authorization"] = "Bearer " + token
    if data is not None and not isinstance(data, bytes):
        data = json.dumps(data).encode()
        request_headers["Content-Type"] = "application/json"
    operation = urllib.request.Request(SERVER + path, data=data, method=method, headers=request_headers)
    try:
        response = urllib.request.urlopen(operation)
    except urllib.error.HTTPError as error:
        response = error
    body = response.read()
    assert response.status == expected, (path, response.status, expected, body.decode(errors="replace"))
    if body and "json" in response.headers.get("Content-Type", ""):
        return json.loads(body)
    return body if body else None


def signed(path, data, connection="department", expected=200):
    global SEQUENCE
    SEQUENCE += 1
    data["requestId"] = str(uuid.uuid4())
    body = json.dumps(data, ensure_ascii=False, separators=(",", ":")).encode()
    timestamp = str(int(time.time()))
    signature = hmac.new(SECRET.encode(), timestamp.encode() + b"\n" + body, hashlib.sha256).hexdigest()
    return request("/api/modules/moodle/" + path, "POST", body, expected=expected, headers={
        "Content-Type": "application/json",
        "X-QSock-Connection": connection,
        "X-QSock-Time": timestamp,
        "X-QSock-Signature": signature,
    })


def launch(subject, course, connection="department"):
    code = signed("launch", {"subject": subject, "courseId": course}, connection)["code"]
    return request("/api/auth/launch", "POST", {
        "code": code, "deviceId": uuid.uuid4().hex, "deviceName": "Moodle integration test",
    })


def course_audience():
    suffix = uuid.uuid4().hex[:8]
    users = [
        {"subject": label + suffix, "userName": label + suffix, "displayName": label,
         "isStudent": label != "teacher"}
        for label in ("teacher", "first", "second")
    ]
    first_group = {"id": 101, "name": "ИСТ-123"}
    second_group = {"id": 102, "name": "ПРИ-123"}
    members = [
        {"subject": users[0]["subject"], "role": "teacher", "groupDetails": []},
        {"subject": users[1]["subject"], "role": "student", "groupDetails": [first_group, second_group]},
        {"subject": users[2]["subject"], "role": "student", "groupDetails": [first_group]},
    ]
    course_id = int(suffix, 16)
    snapshot = {"users": users, "courses": [{"id": course_id, "name": "Поток", "members": members}]}
    signed("sync", snapshot)
    teacher, first, second = [launch(user["subject"], course_id) for user in users]
    teacher_token = teacher["auth"]["accessToken"]
    student_token = first["auth"]["accessToken"]
    first_profile = request("/api/me", token=student_token)
    assert first_profile["userName"] == users[1]["userName"]
    first_id = first_profile["id"]
    second_id = request("/api/me", token=second["auth"]["accessToken"])["id"]
    guild_id = next(
        chat["guildId"] for chat in request("/api/chats", token=teacher_token) if chat["id"] == teacher["chatId"]
    )
    route = f"/api/modules/moodle/spaces/{guild_id}"
    update = {"groupKey": "id:101", "subgroup": 1, "userIds": [first_id]}
    request(route + "/subgroup", "PUT", update, student_token, expected=403)
    request(route + "/subgroup", "PUT", update, teacher_token, expected=204)
    request(route + "/subgroup", "PUT", dict(update, subgroup=2, userIds=[second_id]), teacher_token, expected=204)
    request(route + "/subgroup", "PUT", dict(update, groupKey="id:102", userIds=[second_id]), teacher_token, expected=400)
    request(route + "/subgroup", "PUT", dict(update, groupKey="id:102", subgroup=2), teacher_token, expected=204)

    role_route = f"/api/guilds/{guild_id}/roles"
    role = request(role_route, "POST", {"name": "Староста", "color": "#78ABEF", "position": 20}, teacher_token)
    second_role = request(role_route, "POST", {"name": "Лаборант", "position": 10}, teacher_token)
    for entry in (role, second_role):
        assignment = f"{role_route}/{entry['id']}/members/{first_id}"
        request(assignment, "PUT", {"assigned": True}, student_token, expected=403)
        request(assignment, "PUT", {"assigned": True}, teacher_token, expected=204)

    first_group["name"] = "ИСТ-123 (переименована)"
    signed("sync", snapshot)
    roster = {group["key"]: group for group in request(route + "/groups", token=student_token)}
    assert roster["id:101"]["name"] == first_group["name"]
    assert {row["userId"]: row["subgroup"] for row in roster["id:101"]["members"]} == {first_id: 1, second_id: 2}
    assert [row["subgroup"] for row in roster["id:102"]["members"]] == [2]
    room_members = request(f"/api/chats/{teacher['chatId']}/members", token=student_token)
    assert {role["name"] for row in room_members if row["userId"] == first_id for role in row["roles"]} == {"Староста", "Лаборант"}
    selection = {"groups": [{"key": "id:101", "subgroup": 1}], "excludedUserIds": []}
    request(route + "/calls", "POST", selection, student_token, expected=403)
    request(route + "/calls", "POST", dict(selection, excludedUserIds=[first_id]), teacher_token, expected=400)

    if os.environ.get("QSOCK_TEST_DOTNET"):
        # Вход для проверки адресных приглашений передаётся временным JSON-файлом
        # (QSOCK_COURSE_AUDIENCE_FILE) вместо прежней передачи через stdin.
        # Отдельный TRX с уникальным именем не перезаписывает результат основного Signaling.
        trx_directory = os.environ.get("QSOCK_TRX_DIRECTORY")
        arguments = [
            os.environ["QSOCK_TEST_DOTNET"], "test", "Tests/Signaling/Signaling.csproj",
            "--no-build", "--nologo", "--filter", "FullyQualifiedName~CourseAudience",
        ]
        if os.environ.get("QSOCK_TEST_CONFIGURATION"):
            arguments.extend(["-c", os.environ["QSOCK_TEST_CONFIGURATION"]])
        if trx_directory:
            os.makedirs(trx_directory, exist_ok=True)
            arguments.extend([
                "--logger", f"trx;LogFileName=course-audience-{uuid.uuid4().hex[:8]}.trx",
                "--results-directory", trx_directory,
            ])
        descriptor, audience_file = tempfile.mkstemp(prefix="qsock-course-audience-", suffix=".json")
        try:
            with os.fdopen(descriptor, "w", encoding="utf-8") as handle:
                json.dump({
                    "teacher": teacher["auth"], "invited": first["auth"], "excluded": second["auth"],
                    "route": (route + "/calls").lstrip("/"),
                    "cases": [
                        {"request": selection},
                        {"request": {"groups": [{"key": "id:101"}, {"key": "id:102"}], "excludedUserIds": [second_id]}},
                    ],
                }, handle, ensure_ascii=False)
            print("Запуск отдельного теста CourseAudienceTests (Explicit)...")
            completed = subprocess.run(
                arguments,
                env=dict(os.environ, QSOCK_COURSE_AUDIENCE_FILE=audience_file,
                         QSOCK_TEST_URL=SERVER),
                check=False, timeout=180, capture_output=True, text=True,
            )
            output = (completed.stdout or "") + (completed.stderr or "")
            print(output.strip())
            # Фактическое выполнение именно выбранного теста, а не только код возврата.
            summary = re.search(r"(Passed|Failed)!\s*-\s*Failed:\s*(\d+),\s*Passed:\s*(\d+),\s*"
                                r"Skipped:\s*(\d+),\s*Total:\s*(\d+)", output)
            if completed.returncode != 0:
                raise AssertionError(f"CourseAudienceTests провален (код {completed.returncode}).")
            if not summary:
                raise AssertionError("dotnet test не сообщил сводку NUnit для CourseAudienceTests.")
            passed, total = int(summary.group(3)), int(summary.group(5))
            if total != 1 or passed != 1:
                raise AssertionError(
                    f"Ожидался ровно один выполненный тест CourseAudienceTests, "
                    f"фактически Total={total}, Passed={passed}."
                )
            print("PASS: CourseAudienceTests выполнен и пройден (1/1).")
        finally:
            os.unlink(audience_file)
    request(f"{role_route}/{role['id']}", "DELETE", token=teacher_token, expected=204)
    room_members = request(f"/api/chats/{teacher['chatId']}/members", token=student_token)
    assert [role["name"] for row in room_members if row["userId"] == first_id for role in row["roles"]] == ["Лаборант"]


def main():
    assert any(module["id"] == "moodle" for module in request("/api/ui/manifest")["modules"])
    if os.environ.get("QSOCK_MOODLE_HTTP_FIXTURE"):
        credentials = {
            "userName": "fixture-login", "password": "Moodle-fixture-password49",
            "deviceId": uuid.uuid4().hex, "deviceName": "Moodle password fixture",
        }
        request("/api/auth/register", "POST", credentials, expected=403)
        request("/api/auth/login", "POST", dict(credentials, password="invalid-fixture-password"), expected=401)
        external_login = request("/api/auth/login", "POST", credentials)
        external_profile = request("/api/me", token=external_login["accessToken"])
        assert external_profile["displayName"] == "University login fixture" and external_profile["isStudent"]
        repeated_login = request("/api/auth/login", "POST", dict(credentials, deviceId=uuid.uuid4().hex))
        assert request("/api/me", token=repeated_login["accessToken"])["id"] == external_profile["id"]
        request("/api/auth/login", "POST", dict(credentials, userName="fixture-suspended"), expected=401)
    suffix = uuid.uuid4().hex[:8]
    teacher_subject = "teacher-" + suffix
    student_subject = "student-" + suffix
    course_id = int(uuid.uuid4().hex[:7], 16)
    teacher = {"subject": teacher_subject, "userName": "teacher" + suffix, "displayName": "Test teacher", "isAdmin": True}
    student = {"subject": student_subject, "userName": "student" + suffix, "displayName": "Test student", "isStudent": True}
    course = {"id": course_id, "name": "Управление данными", "members": [
        {"subject": teacher_subject, "role": "teacher", "groups": []},
        {"subject": student_subject, "role": "student", "groups": ["ИСТ-123"]},
    ]}
    snapshot = {"users": [teacher, student], "courses": [course], "fullSnapshot": False}
    signed("sync", snapshot)
    signed("sync", snapshot)
    teacher_launch = launch(teacher_subject, course_id)
    student_launch = launch(student_subject, course_id)
    teacher_token = teacher_launch["auth"]["accessToken"]
    student_token = student_launch["auth"]["accessToken"]
    room_id = teacher_launch["chatId"]
    assert room_id == student_launch["chatId"]
    memberships = request(f"/api/chats/{room_id}/members", token=teacher_token)
    student_member = next(member for member in memberships if member["role"] == "student")
    assert student_member["groups"] == ["ИСТ-123"]
    assert len(request("/api/guilds", token=student_token)) == 1
    request(f"/api/chats/{room_id}/members/{student_member['userId']}", "DELETE", token=teacher_token, expected=403)
    request(f"/api/chats/{room_id}/members/{student_member['userId']}", "PUT", {
        "role": "student", "canWrite": False, "canSpeak": False, "canConnect": True, "canShare": False,
    }, teacher_token, expected=204)
    request(f"/api/chats/{room_id}/messages", "POST", {"text": "Denied", "clientOperationId": str(uuid.uuid4())}, student_token, expected=403)

    start = datetime.now(timezone.utc) + timedelta(days=1)
    lesson = request("/api/modules/moodle/lessons", "POST", {
        "chatId": room_id, "title": "Практическое занятие", "startsAtUtc": start.isoformat(),
        "durationMinutes": 90, "reminder": True, "contactEmail": "teacher@example.test",
        "materials": ["https://example.test/material.pdf"],
    }, teacher_token)
    assert lesson["status"] == "planned"
    recurring_dates = [start + timedelta(weeks=2), start + timedelta(weeks=4)]
    recurring = {
        "chatId": room_id, "title": "Серия занятий", "startsAtUtc": start.isoformat(),
        "durationMinutes": 90, "reminder": True,
        "additionalStartsAtUtc": [date.isoformat() for date in recurring_dates],
    }
    request("/api/modules/moodle/lessons", "POST", recurring, teacher_token)
    actual = [call for call in request("/api/calls", token=student_token) if call["title"] == recurring["title"]]
    assert len(actual) == 3
    assert {datetime.fromisoformat(call["startsAtUtc"]) for call in actual} == {start, *recurring_dates}
    request("/api/modules/moodle/lessons", "POST", dict(recurring,
        additionalStartsAtUtc=[(start + timedelta(weeks=1)).isoformat()]), teacher_token, expected=400)
    request("/api/modules/moodle/lessons", "POST", {
        "chatId": room_id, "title": "Unauthorized", "startsAtUtc": start.isoformat(), "durationMinutes": 90,
    }, student_token, expected=403)
    signed("sync", snapshot)
    updated = request(f"/api/chats/{room_id}/members", token=teacher_token)
    assert not next(member for member in updated if member["role"] == "student")["canWrite"]

    signed("sync", {"users": [teacher, student], "courses": [{"id": course_id + 1, "name": "Учебный сайт", "members": course["members"]}], "fullSnapshot": False}, "cdo")
    cdo_launch = launch(student_subject, course_id + 1, "cdo")
    student_id = request("/api/me", token=student_token)["id"]
    assert request("/api/me", token=cdo_launch["auth"]["accessToken"])["id"] == student_id
    external_teacher = dict(teacher, isAdmin=False)
    external_student = dict(student, isStudent=False, suspended=False)
    signed("sync", {"users": [external_teacher, external_student], "courses": [], "fullSnapshot": False}, "cdo")
    assert request("/api/me", token=teacher_token)["isAdmin"]
    assert request("/api/me", token=student_token)["isStudent"]

    request("/api/admin/policy", "PUT", {"studentsCanCreateGuilds": False, "confirmStudentGuildDeletion": True, "allowRegistration": False, "maxUploadMb": 25}, teacher_token, expected=204)
    request("/api/admin/backup", "POST", token=student_token, expected=403)
    request("/api/admin/audit", token=student_token, expected=403)
    audit = request("/api/admin/audit", token=teacher_token)
    assert any(entry["action"] == "policy.update" for entry in audit), audit
    backup = request("/api/admin/backup", "POST", token=teacher_token)
    assert backup.startswith(b"SQLite format 3\x00")
    assert b"Moodle-fixture-password49" not in backup
    with sqlite3.connect(":memory:") as restored:
        restored.deserialize(backup)
        assert restored.execute("PRAGMA integrity_check").fetchone()[0] == "ok"
        assert restored.execute("SELECT COUNT(*) FROM Calls WHERE lower(Id) = lower(?)", (lesson["id"],)).fetchone()[0] == 1
    request("/api/guilds", "POST", {"name": "Denied"}, student_token, expected=403)
    course["members"] = [course["members"][0]]
    signed("sync", snapshot)
    request(f"/api/chats/{room_id}/messages", token=student_token, expected=403)
    student["suspended"] = True
    signed("sync", snapshot)
    request("/api/me", token=student_token, expected=401)
    print("PASS: signed synchronization, shared identity, immutable course membership, service roles, groups, lesson permissions, local restrictions, admin policy and suspended-account revocation")


if __name__ == "__main__":
    main()
    course_audience()
