#!/usr/bin/env bash
set -euo pipefail
source "$(dirname -- "${BASH_SOURCE[0]}")/common.sh"
[[ $# == 0 ]] || die "Usage: sudo bash scripts/backup.sh"
require_root; require_systemd; require_tools python3 tar; lock_maintenance; require_managed
backup=$(new_backup_path)
was_active=false; systemctl is-active --quiet qsock.service && was_active=true
stop_server
if $was_active; then trap 'systemctl start qsock.service || true' EXIT; fi
backup_stopped "$backup"
