#!/bin/sh
# Proves a backup set can be restored (the restore drill), without touching the shop:
# checksums, a full restore into the scratch database "<PGDATABASE>_verify" (dropped afterwards), the same last
# migration and number of tables as the manifest, and a readable media archive with the recorded number of files.
# Usage: verify.sh <set name>   |   verify.sh --dir <folder> (used by backup.sh before the set gets its name)
set -eu
here=$(dirname "$0")
# shellcheck source=deploy/backup/common.sh
. "$here/common.sh"

if [ "${1:-}" = --dir ]; then
    set=${2:?verify.sh --dir <folder>}
else
    set=$(set_dir "${1:?verify.sh <set name>}")
fi

(cd "$set" && sha256sum -c SHA256SUMS >/dev/null) || fail "checksums do not match in $set"

scratch="${PGDATABASE}_verify"
trap 'drop_database "$scratch" || true' EXIT
recreate_database "$scratch"
pg_restore --no-owner --exit-on-error --dbname="$scratch" "$set/database.dump"

expected=$(manifest "$set" migration)
actual=$(last_migration "$scratch")
[ "$actual" = "$expected" ] || fail "restored migration '$actual', expected '$expected'"
expected=$(manifest "$set" tables)
actual=$(table_count "$scratch")
[ "$actual" = "$expected" ] || fail "restored $actual tables, expected $expected"
expected=$(manifest "$set" media_files)
actual=$(archive_files "$set/media.tar.gz")
[ "$actual" = "$expected" ] || fail "media archive has $actual files, expected $expected"

log "verified $(manifest "$set" name): restore works ($actual media files, migration $(manifest "$set" migration))"
