#!/usr/bin/env bash
set -euo pipefail
source "$(dirname -- "${BASH_SOURCE[0]}")/common.sh"
[[ $# == 0 ]] || die "Usage: sudo bash scripts/uninstall.sh (retains data)"
require_root; require_systemd; require_tools python3; lock_maintenance; require_managed
[[ -t 0 ]] || die "Interactive confirmation required."
read -r -p "Remove Q.Sock service, retaining binaries, data and configuration? Type UNINSTALL: " answer
[[ $answer == UNINSTALL ]] || die "Cancelled."
stop_server
systemctl disable qsock.service
rm -- "$unit"
systemctl daemon-reload
echo "Service removed. All data, binaries, backups, Caddy and LiveKit retained."
echo "To reinstall the service from existing data, use a manual recovery or restore procedure."
