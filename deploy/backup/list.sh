#!/bin/sh
# Lists the backup sets, newest first: name, size, last migration, media files.
set -eu
here=$(dirname "$0")
# shellcheck source=deploy/backup/common.sh
. "$here/common.sh"

[ -d "$BACKUP_DIR" ] || exit 0
set_names | sort -r | while read -r name; do
    set="$BACKUP_DIR/$name"
    printf '%s\t%s KB\t%s\t%s media files\n' "$name" "$(du -sk "$set" | cut -f 1)" \
        "$(manifest "$set" migration)" "$(manifest "$set" media_files)"
done
