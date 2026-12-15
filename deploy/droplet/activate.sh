#!/usr/bin/env bash
# Unpacks an uploaded release (api/ + web/) into its own folder, points `current` at it, restarts
# both services and waits for their health checks. A failed check rolls `current` back.
# Usage: activate.sh <archive.tar.gz> <release-name>
set -euo pipefail

ARCHIVE="$1"
RELEASE="$2"
APP_ROOT=/opt/study-grid
KEEP_RELEASES=5

unpack_release() {
    local target="$APP_ROOT/releases/$RELEASE"
    rm -rf "$target" && mkdir -p "$target"
    tar -xzf "$ARCHIVE" -C "$target"
    # Built on Windows, which has no executable bit to carry.
    chmod 755 "$target/api/StudyGrid.Api"
    chown -R root:root "$target"
    rm -f "$ARCHIVE"
}

switch_current() {
    ln -sfn "$1" "$APP_ROOT/current.tmp"
    mv -T "$APP_ROOT/current.tmp" "$APP_ROOT/current"
    systemctl restart study-grid-api study-grid-web || true
}

healthy() {
    for _ in $(seq 1 40); do
        if curl -fs http://127.0.0.1:5100/api/health >/dev/null && curl -fs -o /dev/null http://127.0.0.1:3100/terms; then
            return 0
        fi
        sleep 1
    done
    return 1
}

prune_releases() {
    ls -1dt "$APP_ROOT"/releases/*/ | tail -n +$((KEEP_RELEASES + 1)) | xargs -r rm -rf
}

previous="$(readlink -f "$APP_ROOT/current" 2>/dev/null || true)"
unpack_release
switch_current "$APP_ROOT/releases/$RELEASE"

if healthy; then
    prune_releases
    echo "Eagle Quest release $RELEASE is live."
    exit 0
fi

echo "Health check failed for $RELEASE. Recent logs:" >&2
journalctl -u study-grid-api -u study-grid-web -n 40 --no-pager >&2
if [ -n "$previous" ] && [ -d "$previous" ]; then
    switch_current "$previous"
    echo "Rolled back to $(basename "$previous")." >&2
fi
exit 1
