#!/usr/bin/env bash
set -euo pipefail
source "$(dirname -- "${BASH_SOURCE[0]}")/common.sh"
[[ $# == 0 ]] || die "Usage: sudo bash scripts/update.sh"
check_payload; require_root; require_systemd; require_tools python3 curl tar; lock_maintenance; require_managed
backup=$(new_backup_path)
previous=$(readlink -f "$install_root/current")
stage_release
was_active=false; systemctl is-active --quiet qsock.service && was_active=true
stop_server
# If backup fails, the original binary has not migrated the database.
if ! (backup_stopped "$backup"); then
    if $was_active; then systemctl start qsock.service || true; fi
    die "Update cancelled before switching release."
fi
activate_release "$release"
if systemctl start qsock.service && wait_health; then
    printf 'Updated successfully. Previous release: %s\n' "$previous"
else
    systemctl disable --now qsock.service || systemctl stop qsock.service || true
    die "Update failed. Server left stopped. Restore the complete backup with restore.sh '$backup'; do not run the old binary on migrated data."
fi
