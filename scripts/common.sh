#!/usr/bin/env bash
# Shared Linux maintenance helpers; not a standalone command.
set -euo pipefail
umask 077
script_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
install_root=/opt/qsock
instance=/etc/qsock
data=/var/lib/qsock
backup_dir=/var/backups/qsock
unit=/etc/systemd/system/qsock.service
payload="$script_dir/../server"

die(){ printf '%s\n' "$*" >&2; exit 1; }
require_root(){ (( EUID == 0 )) || die "Run this command as root (sudo)."; }
require_systemd(){ [[ -d /run/systemd/system ]] && command -v systemctl >/dev/null || die "A running systemd is required."; }
require_tools(){ for tool in "$@"; do command -v "$tool" >/dev/null || die "Missing dependency: $tool"; done; }
lock_maintenance(){ require_tools flock; exec 9>/run/lock/qsock-maintenance.lock; flock -n 9 || die "Another Q.Sock maintenance operation is running."; }
check_payload(){
    [[ $(uname -s) == Linux && $(uname -m) == x86_64 ]] || die "Linux x86_64 required."
    [[ -f $payload/Q.Sock.Server && -f $payload/appsettings.json ]] || die "Extract the complete server ZIP."
}
health_url(){
    python3 - "$instance/instance.json" <<'PY'
import json,sys,urllib.parse
c=json.load(open(sys.argv[1],encoding="utf-8-sig"))
u=urllib.parse.urlsplit(c.get("Urls",""))
if u.scheme!="http" or u.hostname not in ("127.0.0.1","localhost") or not u.port or u.path not in ("","/") or u.query or u.fragment or u.username:
    raise SystemExit("Maintenance supports one loopback HTTP Urls endpoint.")
print("http://127.0.0.1:"+str(u.port)+"/health")
PY
}
wait_health(){
    local url
    url=$(health_url) || return 1
    for ((i=0;i<45;i++)); do
        if systemctl is-active --quiet qsock.service && curl --silent --fail --max-time 2 "$url" >/dev/null; then return 0; fi
        sleep 1
    done
    return 1
}
require_managed(){
    [[ -L $install_root/current && -f $instance/instance.json && -f $unit ]] || die "Not a managed installation. Migrate legacy deployments manually; see README."
    local current
    current=$(readlink -f "$install_root/current")
    [[ $current == "$install_root/releases/"* && -x $current/Q.Sock.Server ]] || die "Unexpected current release path."
    # Refuse nonstandard units/configuration rather than silently omit external data.
    [[ $(systemctl show -p FragmentPath --value qsock.service) == "$unit" ]] || die "Unexpected service unit."
    [[ -z $(systemctl show -p DropInPaths --value qsock.service) ]] || die "Custom systemd drop-ins: use manual backup."
    grep -Fxq 'ExecStart=/opt/qsock/current/Q.Sock.Server --InstanceConfiguration /etc/qsock/instance.json' "$unit" || die "Custom service command."
    [[ -z $(systemctl show -p EnvironmentFiles --value qsock.service) && -z $(systemctl show -p Environment --value qsock.service) ]] || die "Custom environment: use manual backup."
    [[ ! -e $current/appsettings.Local.json ]] || die "Custom release configuration: use manual backup."
    python3 - "$instance/instance.json" <<'PY'
import json,sys
c=json.load(open(sys.argv[1],encoding="utf-8-sig"))
if c.get("State",{}).get("Directory")!="/var/lib/qsock/state" or c.get("Storage",{}).get("Directory")!="/var/lib/qsock/storage":
    raise SystemExit("Custom data directories: use manual backup.")
if c.get("ConnectionStrings",{}).get("ChatDatabase"):
    raise SystemExit("Custom database connection: use manual backup.")
p=c.get("Plugins",{}).get("Directory","Plugins")
if p not in ("Plugins","/etc/qsock/Plugins"):
    raise SystemExit("Custom plugin directory: use manual backup.")
PY
    health_url >/dev/null
}
stage_release(){
    install -d -m 0755 "$install_root/releases"
    release=$(mktemp -d "$install_root/releases/$(date -u +%Y%m%d%H%M%S)-XXXXXXXX")
    cp -R -- "$payload/." "$release"
    chmod -R a+rX,go-w -- "$release"
    chmod 0755 "$release" "$release/Q.Sock.Server"
}
activate_release(){
    local target=$1 link
    link=$(mktemp -d "$install_root/.switch-XXXXXXXX")
    ln -s "$target" "$link/current"
    mv -Tf "$link/current" "$install_root/current"
    rmdir "$link"
}
write_unit(){
    cat > "$unit" <<'UNIT'
[Unit]
Description=Q.Sock server
After=network.target

[Service]
Type=exec
User=qsock
Group=qsock
WorkingDirectory=/opt/qsock/current
ExecStart=/opt/qsock/current/Q.Sock.Server --InstanceConfiguration /etc/qsock/instance.json
Restart=on-failure
RestartSec=5s
UMask=0077
NoNewPrivileges=true
PrivateTmp=true
ProtectHome=true
ProtectSystem=strict
ReadWritePaths=/var/lib/qsock

[Install]
WantedBy=multi-user.target
UNIT
    chmod 0644 "$unit"
    systemctl daemon-reload
}
stop_server(){
    systemctl stop qsock.service
    if systemctl is-active --quiet qsock.service; then die "Server did not stop."; fi
}
backup_stopped(){
    local output=$1 temp current
    current=$(readlink -f "$install_root/current")
    [[ ! -e $output ]] || die "Backup already exists: $output"
    # No symlinked data or external mounts are followed; custom installations need manual backup.
    [[ -z $(find "$instance" "$data" "$current" -type l -print -quit) ]] || die "Symlinked data: use manual backup."
    temp=$(mktemp "$(dirname "$output")/.qsock-backup-XXXXXXXX")
    if ! tar --create --gzip --hard-dereference --file "$temp" --directory / \
        "${instance#/}" "${data#/}" "${current#/}" "${unit#/}"; then
        rm -f "$temp"; die "Backup failed."
    fi
    if ! tar -tzf "$temp" >/dev/null; then rm -f "$temp"; die "Backup verification failed."; fi
    # Link rather than overwrite an existing backup.
    if ! ln "$temp" "$output"; then rm -f "$temp"; die "Cannot publish backup."; fi
    rm -f "$temp"
    printf 'Backup: %s\n' "$output"
}
new_backup_path(){
    install -d -m 0700 "$backup_dir"
    printf '%s/qsock-%s-%s.tar.gz\n' "$backup_dir" "$(date -u +%Y%m%dT%H%M%SZ)" "$(cat /proc/sys/kernel/random/uuid)"
}

validate_backup(){
python3 - "$1" <<'PY'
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
}
