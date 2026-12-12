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
release_name=$(python3 - "$archive" <<'PY'
import tarfile,sys,re
roots=set(); names=set()
with tarfile.open(sys.argv[1],"r:gz") as t:
    for m in t:
        p=m.name.rstrip("/")
        if p in names or any(x in ("",".","..") for x in p.split("/")) or not (m.isfile() or m.isdir()):
            raise SystemExit("Unsafe backup member.")
        names.add(p)
        if p in ("etc/qsock","var/lib/qsock") or p.startswith(("etc/qsock/","var/lib/qsock/")) or p=="etc/systemd/system/qsock.service": continue
        match=re.fullmatch(r"opt/qsock/releases/([0-9]{14}-[A-Za-z0-9]+)(?:/.*)?",p)
        if not match: raise SystemExit("Unexpected backup path.")
        roots.add(match[1])
if len(roots)!=1 or not {"etc/qsock/instance.json","etc/systemd/system/qsock.service","var/lib/qsock/state"}.issubset(names):
    raise SystemExit("Incomplete backup.")
root=next(iter(roots))
if "opt/qsock/releases/"+root+"/Q.Sock.Server" not in names: raise SystemExit("Missing executable.")
print(root)
PY
)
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
    echo "Restored. Pre-restore backup: $backup"
else
    systemctl stop qsock.service || true
    die "Restore did not pass health check. Server stopped. Pre-restore backup: $backup"
fi
