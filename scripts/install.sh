#!/usr/bin/env bash
set -euo pipefail
source "$(dirname -- "${BASH_SOURCE[0]}")/common.sh"
case ${1:-} in --check) check_payload; echo "Linux payload OK"; exit 0;; --help) echo "sudo bash scripts/install.sh (interactive fresh install)"; exit 0;; '') ;; *) die "Use --help";; esac
[[ $# == 0 ]] || die "Unexpected arguments."
check_payload; require_root; require_systemd; lock_maintenance
[[ ! -e $install_root && ! -e $instance && ! -e $data && ! -e $unit && ! -e /etc/qsock.env ]] || die "Existing installation detected. Use update.sh or migrate legacy deployment manually."
if command -v apt-get >/dev/null; then
    apt-get update
    apt-get install -y ca-certificates curl python3 libicu-dev libssl3t64 || die "Install OS dependencies manually for this distribution."
fi
require_tools python3 curl tar openssl
[[ -t 0 ]] || die "Interactive installation requires a terminal."
read -r -p "Administrator login: " admin
[[ $admin =~ ^[a-zA-Z0-9]{1,32}$ ]] || die "Login must contain 1–32 Latin letters or digits."
read -rs -p "Administrator password (at least 8 characters): " password; echo
read -rs -p "Repeat password: " again; echo
[[ ${#password} -ge 8 && ${#password} -le 128 && $password == "$again" ]] || die "Invalid password or mismatch."
unset again
read -r -p "Local HTTP port [5000]: " port; port=${port:-5000}
[[ $port =~ ^[0-9]{1,5}$ ]] && (( 10#$port >= 1024 && 10#$port <= 65535 )) || die "Invalid port."
port=$((10#$port))
read -r -p "Configure Caddy HTTPS reverse proxy? [y/N]: " proxy
domain=""
if [[ $proxy == y || $proxy == Y ]]; then
    read -r -p "Public Q.Sock domain: " domain
    [[ $domain =~ ^[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?\.[A-Za-z]{2,}$ ]] || die "Invalid domain."
    command -v apt-get >/dev/null || die "Install Caddy manually on this system."
    apt-get install -y caddy
    [[ -f /etc/caddy/Caddyfile && ! -e /etc/caddy/qsock.caddy ]] || die "Existing Caddy configuration requires manual integration."
fi
read -r -p "Install LiveKit from a verified local Linux x64 executable? [y/N]: " lk
lkdomain=""; lkbin=""; lkkey=""; lksecret=""
if [[ $lk == y || $lk == Y ]]; then
    [[ -n $domain ]] || die "LiveKit installation requires the Caddy HTTPS option."
    read -r -p "Path to verified livekit-server binary: " lkbin
    [[ -f $lkbin && -x $lkbin ]] || die "LiveKit binary not found or executable."
    [[ ! -e /etc/systemd/system/qsock-livekit.service && ! -e /etc/qsock-livekit && ! -e /usr/local/bin/qsock-livekit ]] || die "LiveKit already exists."
    read -r -p "LiveKit domain: " lkdomain
    [[ $lkdomain =~ ^[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?\.[A-Za-z]{2,}$ && $lkdomain != "$domain" ]] || die "Invalid or duplicate domain."
    lkkey=$(openssl rand -hex 12); lksecret=$(openssl rand -hex 32)
fi
getent group qsock >/dev/null || groupadd --system qsock
id qsock >/dev/null 2>&1 || useradd --system --gid qsock --home-dir "$data" --no-create-home --shell "$(command -v nologin)" qsock
install -d -m 0750 -o root -g qsock "$instance" "$instance/Plugins"
install -d -m 0750 -o qsock -g qsock "$data" "$data/state" "$data/storage"
# Pass the password over stdin, not a command line or environment variable.
printf '%s\0%s\0%s\0%s\0%s\0%s\0' "$admin" "$password" "$port" "$lkdomain" "$lkkey" "$lksecret" | python3 -c '
import json,sys
admin,password,port,domain,key,secret,_=sys.stdin.read().split("\0")
c={"Urls":"http://127.0.0.1:"+port,"State":{"Directory":"/var/lib/qsock/state"},
"Storage":{"Directory":"/var/lib/qsock/storage"},"Bootstrap":{"AdminUser":admin,"AdminPassword":password}}
if domain: c["LiveKit"]={"Url":"wss://"+domain,"ServiceUrl":"http://127.0.0.1:7880","ApiKey":key,"ApiSecret":secret}
with open("/etc/qsock/instance.json","x") as f: json.dump(c,f,indent=2)
'
unset password
chown root:qsock "$instance/instance.json"; chmod 0640 "$instance/instance.json"
if [[ -n $lkdomain ]]; then
    install -m 0755 "$lkbin" /usr/local/bin/qsock-livekit
    install -d -m 0750 -o root -g qsock /etc/qsock-livekit
    printf 'port: 7880\nbind_addresses: ["127.0.0.1"]\nrtc:\n  tcp_port: 7881\n  udp_port: 7882\n  use_external_ip: true\nkeys:\n  %s: %s\n' "$lkkey" "$lksecret" > /etc/qsock-livekit/livekit.yaml
    chown root:qsock /etc/qsock-livekit/livekit.yaml; chmod 0640 /etc/qsock-livekit/livekit.yaml
    cat >/etc/systemd/system/qsock-livekit.service <<'UNIT'
[Unit]
Description=Q.Sock LiveKit media server
After=network-online.target
[Service]
User=qsock
Group=qsock
ExecStart=/usr/local/bin/qsock-livekit --config /etc/qsock-livekit/livekit.yaml
Restart=on-failure
NoNewPrivileges=true
PrivateTmp=true
[Install]
WantedBy=multi-user.target
UNIT
    systemctl daemon-reload; systemctl enable --now qsock-livekit.service
fi
stage_release; activate_release "$release"; write_unit
systemctl enable --now qsock.service
wait_health || die "Server did not pass health check. Inspect journalctl -u qsock.service. Configuration retained."
# Bootstrap password is needed only for initial account creation.
python3 - "$instance/instance.json" <<'PY'
import json,sys,os
p=sys.argv[1]
c=json.load(open(p))
c.pop("Bootstrap",None)
tmp=p+".tmp"
with open(tmp,"x") as f: json.dump(c,f,indent=2)
s=os.stat(p); os.chown(tmp,s.st_uid,s.st_gid); os.chmod(tmp,0o640)
os.replace(tmp,p)
PY
if [[ -n $domain ]]; then
    printf '%s {\n    reverse_proxy 127.0.0.1:%s\n}\n' "$domain" "$port" >/etc/caddy/qsock.caddy
    if [[ -n $lkdomain ]]; then printf '%s {\n    reverse_proxy 127.0.0.1:7880\n}\n' "$lkdomain" >>/etc/caddy/qsock.caddy; fi
    cp -p /etc/caddy/Caddyfile /etc/caddy/Caddyfile.qsock-before
    printf '\nimport /etc/caddy/qsock.caddy\n' >>/etc/caddy/Caddyfile
    if ! caddy validate --config /etc/caddy/Caddyfile || ! systemctl reload caddy; then
        mv /etc/caddy/Caddyfile.qsock-before /etc/caddy/Caddyfile
        rm /etc/caddy/qsock.caddy
        die "Caddy configuration failed. Q.Sock remains installed locally."
    fi
    echo "Configure DNS and allow TCP 80/443 at the external firewall."
    [[ -z $lkdomain ]] || echo "LiveKit additionally needs TCP 7881 and UDP 7882 reachable publicly."
fi
echo "Q.Sock installed. Configuration: $instance/instance.json"
