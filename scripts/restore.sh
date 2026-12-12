#!/usr/bin/env bash
set -euo pipefail
source "$(dirname -- "${BASH_SOURCE[0]}")/common.sh"
[[ $# == 1 ]] || die "Usage: sudo bash scripts/restore.sh /var/backups/qsock/backup.tar.gz"
require_root; require_systemd; require_tools python3 tar curl; lock_maintenance; require_managed
archive=$(realpath -- "$1")
[[ -f $archive ]] || die "Backup not found."
[[ -t 0 ]] || die "Restore requires interactive confirmation."
read -r -p "Restore database, configuration, keys, attachments and server binary? Type RESTORE: " answer
[[ $answer == RESTORE ]] || die "Cancelled."
# Validate all entries before extraction. No links, devices, traversal or unexpected roots.
release_name=$(validate_backup "$archive")
stage=$(mktemp -d /var/tmp/qsock-restore-XXXXXXXX)
trap 'rm -rf -- "$stage"' EXIT
tar -xzf "$archive" -C "$stage" --no-same-owner --no-same-permissions
# Prepare replacement trees on their target filesystems before stopping the service.
stamp=$(date -u +%Y%m%d%H%M%S)-$(cat /proc/sys/kernel/random/uuid)
new_instance="$instance.restore-$stamp"; new_data="$data.restore-$stamp"
cp -a "$stage/etc/qsock" "$new_instance"; cp -a "$stage/var/lib/qsock" "$new_data"
chown -R root:qsock "$new_instance"; chown -R qsock:qsock "$new_data"
chmod -R u+rwX,go-rwx "$new_data"; chmod -R u+rwX,g+rX,g-w,o-rwx "$new_instance"
restored=$(mktemp -d "$install_root/releases/$(date -u +%Y%m%d%H%M%S)-XXXXXXXX")
cp -a "$stage/opt/qsock/releases/$release_name/." "$restored"
chmod -R a+rX,go-w "$restored"; chmod 0755 "$restored" "$restored/Q.Sock.Server"
stop_server
# Preserve the current installation as a separate pre-restore snapshot.
backup=$(new_backup_path); backup_stopped "$backup"
mv "$instance" "$instance.before-$stamp"; mv "$new_instance" "$instance"
mv "$data" "$data.before-$stamp"; mv "$new_data" "$data"
activate_release "$restored"; write_unit
if systemctl start qsock.service && wait_health; then
    systemctl enable qsock.service
    echo "Restored. Pre-restore backup: $backup"
else
    systemctl disable --now qsock.service || systemctl stop qsock.service || true
    die "Restore did not pass health check. Server stopped. Pre-restore backup: $backup"
fi
