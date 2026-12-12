#!/usr/bin/env bash
set -euo pipefail
source "$(dirname -- "${BASH_SOURCE[0]}")/common.sh"
require_root; require_systemd; require_tools python3 curl
require_managed
printf 'Release: %s\n' "$(readlink -f "$install_root/current")"
printf 'Service: '; systemctl is-active qsock.service || true
printf 'Health: '; if curl --silent --fail --max-time 5 "$(health_url)" >/dev/null; then echo OK; else echo FAILED; fi
df -h "$data" "$install_root"
if [[ -e $data/state/chat.db ]]; then
    python3 - "$data/state/chat.db" <<'PY'
import sqlite3,sys
with sqlite3.connect("file:"+sys.argv[1]+"?mode=ro",uri=True,timeout=5) as db:
    print("SQLite quick_check:",db.execute("PRAGMA quick_check").fetchone()[0])
PY
else echo "SQLite database missing"; fi
for service in caddy qsock-livekit; do printf '%s: ' "$service"; systemctl is-active "$service" || true; done
echo "For errors inspect journalctl -u qsock.service locally; do not share secrets."
