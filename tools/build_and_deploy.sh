#!/bin/bash
# Build the console package and upload the changed files to the console over FTP.
#
# Uploads the NRO, Switch2Compat.dll and override.cfg. Before overwriting, the files
# currently on the console are saved locally under dist/console-backup-<time>/ and the
# current NRO is also kept on the SD card as <name>-<time>.nro.backup.
#
# Usage: tools/build_and_deploy.sh host:port          (build, then upload)
#        SKIP_BUILD=1 tools/build_and_deploy.sh host:port
#        (upload the existing dist/switch/sts2)
set -euo pipefail

ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
cd "$ROOT"

if [ "$#" -ne 1 ]; then
    echo "Usage: $0 <console-ftp-host:port>" >&2
    exit 2
fi
FTP_ADDRESS=$1
REMOTE=/switch/sts2
NRO=STS2.nro
STAMP=$(date +%Y%m%d-%H%M%S)
PACKAGE="$ROOT/dist/switch/sts2"
BACKUP="$ROOT/dist/console-backup-$STAMP"
mkdir -p "$ROOT/dist"
LOG="$ROOT/dist/build-and-deploy-$STAMP.log"
exec > >(tee "$LOG") 2>&1

ftp_url() { printf 'ftp://%s%s' "$FTP_ADDRESS" "$1"; }
sha() { shasum -a 256 "$1" | cut -d' ' -f1; }

echo "== $(date) build-and-deploy, log: $LOG"

if [ "${SKIP_BUILD:-0}" != 1 ]; then
    docker info >/dev/null 2>&1 || { echo "Docker is not running; start Docker Desktop and retry." >&2; exit 1; }
    echo "== make package (CoreCLR, Spine, Godot, Switch2Compat, verify, package)"
    make package ${JOBS:+JOBS=$JOBS}
fi

for f in "$PACKAGE/$NRO" "$PACKAGE/override.cfg" "$PACKAGE/data_sts2_switch2_arm64/Switch2Compat.dll"; do
    [ -f "$f" ] || { echo "Missing package file: $f" >&2; exit 1; }
done

echo "== checking the console FTP server at $FTP_ADDRESS"
curl -fsS --max-time 15 "$(ftp_url "$REMOTE/")" >/dev/null \
    || { echo "Cannot list $REMOTE on ftp://$FTP_ADDRESS (is the FTP server running on the console?)" >&2; exit 1; }

echo "== saving the console's current files to $BACKUP"
mkdir -p "$BACKUP/data_sts2_switch2_arm64"
curl -fsS "$(ftp_url "$REMOTE/$NRO")" -o "$BACKUP/$NRO"
curl -fsS "$(ftp_url "$REMOTE/override.cfg")" -o "$BACKUP/override.cfg" || echo "(no override.cfg on the console)"
curl -fsS "$(ftp_url "$REMOTE/data_sts2_switch2_arm64/Switch2Compat.dll")" -o "$BACKUP/data_sts2_switch2_arm64/Switch2Compat.dll" \
    || echo "(no Switch2Compat.dll on the console)"

echo "== keeping the current NRO on the SD card as ${NRO%.nro}-$STAMP.nro.backup"
curl -fsS -T "$BACKUP/$NRO" "$(ftp_url "$REMOTE/${NRO%.nro}-$STAMP.nro.backup")"

upload() {
    local local_path=$1 remote_path=$2
    echo "-- upload $remote_path ($(sha "$local_path"))"
    curl -fsS -T "$local_path" "$(ftp_url "$remote_path")"
    local check
    check=$(mktemp)
    curl -fsS "$(ftp_url "$remote_path")" -o "$check"
    if [ "$(sha "$check")" != "$(sha "$local_path")" ]; then
        rm -f "$check"
        echo "Verification failed for $remote_path; the console copy differs from the upload." >&2
        exit 1
    fi
    rm -f "$check"
}

echo "== uploading the new build"
upload "$PACKAGE/$NRO" "$REMOTE/$NRO"
upload "$PACKAGE/data_sts2_switch2_arm64/Switch2Compat.dll" "$REMOTE/data_sts2_switch2_arm64/Switch2Compat.dll"
upload "$PACKAGE/override.cfg" "$REMOTE/override.cfg"

echo "== done"
echo "NRO              $(sha "$PACKAGE/$NRO")"
echo "Switch2Compat.dll $(sha "$PACKAGE/data_sts2_switch2_arm64/Switch2Compat.dll")"
echo "Previous NRO kept as $REMOTE/${NRO%.nro}-$STAMP.nro.backup and in $BACKUP"
