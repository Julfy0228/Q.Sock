#!/usr/bin/env bash
# Run only in a dedicated, disposable GitHub-hosted Linux runner. Uses real systemd.
set -euo pipefail
[[ "${GITHUB_ACTIONS:-}" == true && "${RUNNER_ENVIRONMENT:-}" == github-hosted ]] || { echo "Disposable GitHub-hosted runner required"; exit 1; }
package=$(realpath "${1:?extracted package required}")
[[ -f $package/scripts/install.sh && -f $package/server/Q.Sock.Server ]]
for path in /opt/qsock /etc/qsock /var/lib/qsock /etc/systemd/system/qsock.service /var/backups/qsock; do
    [[ ! -e $path ]] || { echo "Existing installation: $path"; exit 1; }
done
trap 'sudo journalctl -u qsock.service --no-pager -n 40 || true' ERR
sudo apt-get update -qq
sudo apt-get install -y expect
export QSOCK_TEST_PACKAGE="$package"
# Dummy credentials and isolated state; no external DNS or media service.
expect <<'EXPECT'
set timeout 240
spawn sudo bash $env(QSOCK_TEST_PACKAGE)/scripts/install.sh
expect "Administrator login:" {send "ciadmin\r"}
expect "Administrator password" {send "ci test password\r"}
expect "Repeat password:" {send "ci test password\r"}
expect "Local HTTP port" {send "15210\r"}
expect "Configure Caddy HTTPS reverse proxy?" {send "n\r"}
expect "Install LiveKit" {send "n\r"}
expect eof
set result [wait]
exit [lindex $result 3]
EXPECT
health(){
    for ((i=0;i<30;i++)); do
        if curl -fsS --max-time 2 http://127.0.0.1:15210/health >/dev/null; then return; fi
        sleep 1
    done
    return 1
}
verify_admin(){
    local response
    response=$(curl -fsS http://127.0.0.1:15210/api/auth/login \
        -H 'Content-Type: application/json' \
        -d '{"userName":"ciadmin","password":"ci test password","deviceId":"maintenance-ci","deviceName":"CI"}')
    python3 -c 'import json,sys; assert json.load(sys.stdin)["accessToken"]' <<< "$response"
}
health; verify_admin
sudo python3 -c 'import json; assert "Bootstrap" not in json.load(open("/etc/qsock/instance.json"))'
sudo -u qsock bash -c 'printf original > /var/lib/qsock/storage/maintenance-marker'
sudo bash "$package/scripts/backup.sh"
health
archive=$(sudo find /var/backups/qsock -maxdepth 1 -name '*.tar.gz' -print -quit)
[[ -n $archive ]]
sudo bash "$package/scripts/update.sh"
health; verify_admin
[[ $(sudo cat /var/lib/qsock/storage/maintenance-marker) == original ]]
sudo -u qsock bash -c 'printf changed > /var/lib/qsock/storage/maintenance-marker'
export QSOCK_TEST_ARCHIVE="$archive"
expect <<'EXPECT'
set timeout 180
spawn sudo bash $env(QSOCK_TEST_PACKAGE)/scripts/restore.sh $env(QSOCK_TEST_ARCHIVE)
expect "Type RESTORE:" {send "RESTORE\r"}
expect eof
set result [wait]
exit [lindex $result 3]
EXPECT
health; verify_admin
[[ $(sudo cat /var/lib/qsock/storage/maintenance-marker) == original ]]
sudo bash "$package/scripts/doctor.sh"
expect <<'EXPECT'
set timeout 60
spawn sudo bash $env(QSOCK_TEST_PACKAGE)/scripts/uninstall.sh
expect "Type UNINSTALL:" {send "UNINSTALL\r"}
expect eof
set result [wait]
exit [lindex $result 3]
EXPECT
[[ ! -e /etc/systemd/system/qsock.service ]]
[[ $(sudo cat /var/lib/qsock/storage/maintenance-marker) == original ]]
echo "Installation, backup, update, restore, doctor and uninstall passed."
