#!/usr/bin/env bash
set -euo pipefail

check=false
case ${1:-} in
  --check) check=true ;;
  '') ;;
  *) printf 'Usage: %s [--check]\n' "$0" >&2; exit 2 ;;
esac
if [[ $# -gt 1 ]]; then
  printf 'Usage: %s [--check]\n' "$0" >&2
  exit 2
fi

if [[ $(uname -s) != Linux || $(uname -m) != x86_64 ]]; then
  printf 'This archive requires Linux x86_64.\n' >&2
  exit 1
fi

script_dir=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
payload="$script_dir/../server"
if [[ ! -f $payload/Q.Sock.Server || ! -f $payload/appsettings.json ]]; then
  printf 'Extract the entire archive before running install.sh.\n' >&2
  exit 1
fi
if $check; then
  printf 'Linux x86_64 and the extracted Q.Sock payload are available.\n'
  exit 0
fi

if (( EUID != 0 )); then
  printf 'Run sudo bash install.sh to install Q.Sock.\n' >&2
  exit 1
fi
if ! command -v systemctl >/dev/null || [[ ! -d /run/systemd/system ]]; then
  printf 'This installer requires a running systemd instance.\n' >&2
  exit 1
fi

install_root=/opt/qsock
instance=/etc/qsock
data=/var/lib/qsock
if [[ -e $install_root/current && ! -L $install_root/current ]]; then
  printf '%s/current already exists and is not a symbolic link.\n' "$install_root" >&2
  exit 1
fi

if ! getent group qsock >/dev/null; then
  groupadd --system qsock
fi
if ! id qsock >/dev/null 2>&1; then
  useradd --system --gid qsock --home-dir "$data" --no-create-home --shell "$(command -v nologin)" qsock
fi
install -d -m 0750 -o root -g qsock "$instance"
install -d -m 0750 -o root -g qsock "$instance/Plugins"
install -d -m 0750 -o qsock -g qsock "$data" "$data/state" "$data/storage"
if [[ ! -e $instance/instance.json ]]; then
  (
    umask 0077
    cat > "$instance/instance.json" <<'JSON'
{
  "Urls": "http://127.0.0.1:5000",
  "State": { "Directory": "/var/lib/qsock/state" },
  "Storage": { "Directory": "/var/lib/qsock/storage" }
}
JSON
  )
  chown root:qsock "$instance/instance.json"
  chmod 0640 "$instance/instance.json"
fi

install -d -m 0755 "$install_root/releases"
release=$(mktemp -d -- "$install_root/releases/$(date -u +%Y%m%d%H%M%S)-XXXXXXXX")
cp -R -- "$payload/." "$release"
chmod -R a+rX,go-w -- "$release"
chmod 0755 -- "$release" "$release/Q.Sock.Server"

unit="$release/qsock.service"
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

previous_release=$(readlink -- "$install_root/current" || true)
ln -s -- "$release" "$release/current"
mv -Tf -- "$release/current" "$install_root/current"
if ! (
  set +e
  install -m 0644 "$unit" /etc/systemd/system/qsock.service &&
    systemctl daemon-reload &&
    systemctl enable qsock.service &&
    systemctl restart qsock.service
); then
  if [[ -n $previous_release ]]; then
    ln -s -- "$previous_release" "$release/current"
    mv -Tf -- "$release/current" "$install_root/current"
    systemctl restart qsock.service || true
  fi
  printf 'Q.Sock installation failed. Inspect systemctl status qsock.service.\n' >&2
  exit 1
fi
printf 'Q.Sock service registered. Configuration: %s/instance.json\n' "$instance"
