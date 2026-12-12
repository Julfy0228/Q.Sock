#!/usr/bin/env bash
set -euo pipefail
repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)
source "$repo/scripts/common.sh"
temp=$(mktemp -d)
trap 'rm -rf -- "$temp"' EXIT
python3 - "$temp" <<'PY'
import io,sys,tarfile,pathlib
root=pathlib.Path(sys.argv[1])
valid=["etc/qsock/instance.json","etc/systemd/system/qsock.service","var/lib/qsock/state","opt/qsock/releases/20261212120000-abcdefgh/Q.Sock.Server"]
def make(filename,extra=None):
    with tarfile.open(root/filename,"w:gz") as t:
        for name in valid:
            m=tarfile.TarInfo(name)
            if name.endswith("/state"): m.type=tarfile.DIRTYPE; t.addfile(m)
            else: m.size=1;t.addfile(m,io.BytesIO(b"x"))
        if extra: t.addfile(extra)
make("valid.tar.gz")
make("traversal.tar.gz",tarfile.TarInfo("etc/qsock/../../etc/passwd"))
m=tarfile.TarInfo("etc/qsock/link");m.type=tarfile.SYMTYPE;m.linkname="/etc/passwd";make("link.tar.gz",m)
make("outside.tar.gz",tarfile.TarInfo("etc/passwd"))
make("duplicate.tar.gz",tarfile.TarInfo(valid[0]))
PY
[[ $(validate_backup "$temp/valid.tar.gz") == 20261212120000-abcdefgh ]]
for bad in traversal link outside duplicate; do
    if validate_backup "$temp/$bad.tar.gz" >/dev/null 2>&1; then
        echo "Unsafe backup accepted: $bad" >&2; exit 1
    fi
done
# Exercise the loopback health URL parser without systemd or root privileges.
instance="$temp"
printf '%s' '{"Urls":"http://127.0.0.1:5210"}' > "$instance/instance.json"
[[ $(health_url) == http://127.0.0.1:5210/health ]]
printf '%s' '{"Urls":"http://external.example:5210"}' > "$instance/instance.json"
if health_url >/dev/null 2>&1; then echo "Non-loopback endpoint accepted" >&2; exit 1; fi
echo "Maintenance helper tests passed."
