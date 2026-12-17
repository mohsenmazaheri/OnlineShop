#!/bin/sh
# The backup container's command: one backup a day at BACKUP_TIME (HH:MM, UTC), and one at start when the last good
# backup is more than a day old (a new shop, or the container was down). A failed backup is logged and the container
# turns unhealthy (healthy.sh) until the next one succeeds.
# BACKUP_MAX_RUNS (tests only) stops after that many backups; 0 = run for ever.
set -eu
here=$(dirname "$0")
# shellcheck source=deploy/backup/common.sh
. "$here/common.sh"

BACKUP_TIME=${BACKUP_TIME:-01:30}
echo "$BACKUP_TIME" | grep -Eq '^([01][0-9]|2[0-3]):[0-5][0-9]$' || fail "BACKUP_TIME must be HH:MM (UTC), not $BACKUP_TIME"
max=${BACKUP_MAX_RUNS:-0}
runs=0

run() {
    sh "$here/backup.sh" scheduled >/dev/null || log "backup FAILED; the next try is at $BACKUP_TIME UTC"
    runs=$((runs + 1))
    if [ "$max" -gt 0 ] && [ "$runs" -ge "$max" ]; then exit 0; fi
}

log "daily backups at $BACKUP_TIME UTC into $BACKUP_DIR, kept $BACKUP_KEEP_DAYS days"
recent_success || run
done_on=""
while :; do
    today=$(date -u +%Y%m%d)
    if [ "$(date -u +%H:%M)" = "$BACKUP_TIME" ] && [ "$done_on" != "$today" ]; then
        done_on=$today
        run
    fi
    sleep 20
done
