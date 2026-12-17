#!/bin/sh
# Makes one backup set of the shop in BACKUP_DIR and prints its name as the last line of output:
#   database.dump   pg_dump custom format (the whole database, Data Protection keys included)
#   media.tar.gz    the uploaded images and videos (MEDIA_DIR)
#   manifest.txt    what a restore must reproduce (last migration, tables, media files) and, from update.sh, the images
#   SHA256SUMS      checksums of the two files
# The set is first written to a hidden folder and verified by a test restore (verify.sh, unless BACKUP_VERIFY=false);
# only a verified set gets its name. Then sets older than BACKUP_KEEP_DAYS are removed, keeping at least BACKUP_KEEP_MIN.
# Usage: backup.sh [label]   label = scheduled | pre-update | manual (default)
set -eu
umask 077
here=$(dirname "$0")
# shellcheck source=deploy/backup/common.sh
. "$here/common.sh"

label=${1:-manual}
case $label in '' | *[!a-z-]*) fail "the label has only lower-case letters and '-'" ;; esac
[ -d "$MEDIA_DIR" ] || fail "no media folder at $MEDIA_DIR"
mkdir -p "$BACKUP_DIR"
# Leftovers of an interrupted run (a stopped container) after a day.
find "$BACKUP_DIR" -mindepth 1 -maxdepth 1 -name '.*.partial' -mmin +1440 -exec rm -rf {} + 2>/dev/null || true

name="$(date -u +%Y%m%d-%H%M%S)-$label"
work="$BACKUP_DIR/.$name.partial"
mkdir "$work"
trap 'rm -rf "$work"' EXIT

log "backup $name: database $PGDATABASE"
pg_dump --format=custom --file="$work/database.dump"
log "backup $name: media"
tar -C "$MEDIA_DIR" -czf - . >"$work/media.tar.gz"

{
    echo "name=$name"
    echo "created_utc=$(date -u +%Y-%m-%dT%H:%M:%SZ)"
    echo "database=$PGDATABASE"
    echo "server=$(sql_value "$PGDATABASE" 'SHOW server_version')"
    echo "migration=$(last_migration "$PGDATABASE")"
    echo "tables=$(table_count "$PGDATABASE")"
    echo "media_files=$(archive_files "$work/media.tar.gz")"
    echo "images=${BACKUP_IMAGES:-}"
} >"$work/manifest.txt"
(cd "$work" && sha256sum database.dump media.tar.gz >SHA256SUMS)

if [ "${BACKUP_VERIFY:-true}" != false ]; then
    sh "$here/verify.sh" --dir "$work"
fi

mv "$work" "$BACKUP_DIR/$name"
trap - EXIT
touch "$BACKUP_DIR/.last-success"
log "backup $name: done ($(du -sk "$BACKUP_DIR/$name" | cut -f 1) KB)"

# Retention: a set's name starts with its UTC time (YYYYMMDD-HHMMSS), compared here as one 14-digit number.
# Oldest first, while more than BACKUP_KEEP_MIN sets remain.
cutoff=$(date -u -d "@$(($(date -u +%s) - BACKUP_KEEP_DAYS * 86400))" +%Y%m%d%H%M%S)
left=$(set_names | wc -l)
for dir in "$BACKUP_DIR"/*; do
    old=${dir##*/}
    is_set_name "$old" || continue
    [ "$left" -gt "$BACKUP_KEEP_MIN" ] || break
    if [ "$(echo "$old" | cut -d - -f 1-2 | tr -d -)" -lt "$cutoff" ]; then
        log "removing $old (older than $BACKUP_KEEP_DAYS days)"
        rm -rf "${BACKUP_DIR:?}/$old"
        left=$((left - 1))
    fi
done

echo "$name"
