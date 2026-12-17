# shellcheck shell=sh disable=SC2034  # sourced: the settings are used by the scripts that source this file
# Shared by the backup scripts (POSIX sh: busybox in the postgres:18-alpine image, also bash).
# Connection: the libpq variables PGHOST PGPORT PGUSER PGPASSWORD PGDATABASE.

BACKUP_DIR=${BACKUP_DIR:-/backups}
MEDIA_DIR=${MEDIA_DIR:-/media}
BACKUP_KEEP_DAYS=${BACKUP_KEEP_DAYS:-14}
BACKUP_KEEP_MIN=${BACKUP_KEEP_MIN:-3}
# Database used for CREATE/DROP DATABASE (the shop's own database cannot be dropped while connected to it).
PGMAINTENANCE_DB=${PGMAINTENANCE_DB:-postgres}

log() { echo "$(date -u +%Y-%m-%dT%H:%M:%SZ) $*" >&2; }
fail() { log "ERROR: $*"; exit 1; }

case $BACKUP_KEEP_DAYS in '' | *[!0-9]*) fail "BACKUP_KEEP_DAYS must be a number of days" ;; esac
case $BACKUP_KEEP_MIN in '' | *[!0-9]*) fail "BACKUP_KEEP_MIN must be a number" ;; esac
: "${PGDATABASE:?PGDATABASE is not set}"

# Backup set names: the UTC time it was made and a label, e.g. 20261217-013000-scheduled.
is_set_name() { echo "$1" | grep -Eq '^[0-9]{8}-[0-9]{6}-[a-z-]+$'; }

# The set names in BACKUP_DIR, oldest first (a glob sorts them; names sort as time).
set_names() {
    for _set_path in "$BACKUP_DIR"/*; do
        _set_name=${_set_path##*/}
        if [ -d "$_set_path" ] && is_set_name "$_set_name"; then
            echo "$_set_name"
        fi
    done
}

# A set's folder from its name (sets live in BACKUP_DIR; names are made by backup.sh).
set_dir() {
    case $1 in
        '' | *[!0-9a-z-]*) fail "not a backup set name: $1" ;;
    esac
    [ -f "$BACKUP_DIR/$1/manifest.txt" ] || fail "no backup set $1 in $BACKUP_DIR"
    echo "$BACKUP_DIR/$1"
}

# One value of a set's manifest.txt (key=value lines; the value may contain '=').
manifest() { sed -n "s/^$2=//p" "$1/manifest.txt" | head -n 1; }

# SQL on the maintenance database; the database name goes in as a psql variable (quoted with :"db").
maintenance_sql() {
    db=$1
    shift
    printf '%s\n' "$@" | psql -X -q -v ON_ERROR_STOP=1 -v db="$db" -d "$PGMAINTENANCE_DB" >/dev/null
}

# Replaces a database with an empty one owned by the connecting user (other sessions are ended).
recreate_database() {
    maintenance_sql "$1" \
        'DROP DATABASE IF EXISTS :"db" WITH (FORCE);' \
        'CREATE DATABASE :"db" TEMPLATE template0 ENCODING '"'UTF8'"';'
}

drop_database() { maintenance_sql "$1" 'DROP DATABASE IF EXISTS :"db" WITH (FORCE);'; }

# One value from a query (psql.exe on Windows ends lines with CR LF).
sql_value() { psql -X -A -t -q -d "$1" -c "$2" | tr -d '\r'; }

# Facts of a database that a restored copy must repeat: the last applied EF migration and the number of tables.
last_migration() {
    # Nothing on a database the API has not migrated yet (a first install).
    [ "$(sql_value "$1" "SELECT to_regclass('public.\"__EFMigrationsHistory\"') IS NOT NULL")" = t ] || return 0
    sql_value "$1" 'SELECT * FROM "__EFMigrationsHistory" ORDER BY 1 DESC LIMIT 1' | cut -d '|' -f 1
}

table_count() {
    sql_value "$1" "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'"
}

# Files (not folders) in a media archive.
archive_files() { tar -tzf - <"$1" | grep -cv '/$' || true; }

# Whether the last good backup is less than a day and two hours old.
recent_success() { [ -n "$(find "$BACKUP_DIR/.last-success" -mmin -1560 2>/dev/null)" ]; }
