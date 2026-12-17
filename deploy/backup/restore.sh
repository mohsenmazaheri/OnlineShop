#!/bin/sh
# Replaces the shop's database and media with a backup set. Stop the API and web first (deploy/restore.sh does,
# and puts the images of a pre-update set back).
# Usage: restore.sh --replace <set name>
set -eu
here=$(dirname "$0")
# shellcheck source=deploy/backup/common.sh
. "$here/common.sh"

[ "${1:-}" = --replace ] || fail "usage: restore.sh --replace <set name> (the current database and media are lost)"
set=$(set_dir "${2:?restore.sh --replace <set name>}")
(cd "$set" && sha256sum -c SHA256SUMS >/dev/null) || fail "checksums do not match in $set"
[ -d "$MEDIA_DIR" ] || fail "no media folder at $MEDIA_DIR"

log "restoring $(manifest "$set" name) into database $PGDATABASE"
recreate_database "$PGDATABASE"
pg_restore --no-owner --exit-on-error --single-transaction --dbname="$PGDATABASE" "$set/database.dump"

log "restoring media into $MEDIA_DIR"
# The folder itself stays (a volume, owned by the API's user); tar keeps the files' owners.
find "$MEDIA_DIR" -mindepth 1 -delete
tar -C "$MEDIA_DIR" -xzf - <"$set/media.tar.gz"

log "restored $(manifest "$set" name) (migration $(manifest "$set" migration))"
