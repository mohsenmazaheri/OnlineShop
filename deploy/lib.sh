# shellcheck shell=bash
# Shared by deploy/update.sh and deploy/restore.sh (bash: Linux, macOS, Git Bash on Windows).

deploy_dir=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
compose_file="$deploy_dir/docker-compose.yml"
env_file=""
project=""

say() { echo "$(date -u +%H:%M:%S) $*"; }
die() {
    echo "ERROR: $*" >&2
    exit 1
}

# Selects a shop by its env file; COMPOSE_PROJECT_NAME in that file names its stack (several shops on one host).
use_shop() {
    env_file=$1
    [[ -f $env_file ]] || die "no env file $env_file"
    project=$(sed -n 's/^COMPOSE_PROJECT_NAME=//p' "$env_file" | tail -n 1 | tr -d "\r\"'")
}

compose() {
    if [[ -n $project ]]; then
        docker compose -f "$compose_file" --env-file "$env_file" -p "$project" "$@"
    else
        docker compose -f "$compose_file" --env-file "$env_file" "$@"
    fi
}

# The image ids the running api and web containers use ("api=sha256:...;web=sha256:..."), for a rollback.
running_images() {
    local service id images=""
    for service in api web; do
        id=$(compose ps -q "$service")
        [[ -n $id ]] && images+="$service=$(docker inspect --format '{{.Image}}' "$id");"
    done
    echo "$images"
}

# The image reference compose starts for one service, read from the resolved compose file. Never
# "compose config --images <service>": that also lists the images of the services it depends on (api → db), and
# tagging an old API image as the PostgreSQL image breaks the database container.
service_image() {
    compose config | tr -d '\r' | awk -v service="$1" '
        /^[^ ]/ { in_services = ($0 == "services:"); next }
        in_services && /^  [^ ]/ { current = $1; sub(/:$/, "", current); next }
        in_services && current == service && /^    image: / { sub(/^    image: /, ""); gsub(/"/, ""); print; exit }'
}

# A backup set made in the backup container; prints its name.
backup_now() {
    local label=$1 images=${2:-} name
    name=$(compose run --rm -T -e BACKUP_IMAGES="$images" backup sh /scripts/backup.sh "$label" | tail -n 1 | tr -d '\r')
    [[ $name =~ ^[0-9]{8}-[0-9]{6}-$label$ ]] || return 1
    echo "$name"
}

# Waits until the API answers /health/ready (it migrates the database first), asked from the web container.
wait_ready() {
    local limit=${UPDATE_WAIT_SECONDS:-300} waited=0
    until compose exec -T web wget -q -O /dev/null http://api:8080/health/ready >/dev/null 2>&1; do
        ((waited >= limit)) && return 1
        sleep "${UPDATE_POLL_SECONDS:-5}"
        waited=$((waited + ${UPDATE_POLL_SECONDS:-5}))
    done
}

# The calling script's opening comment (its help).
usage() { awk 'NR > 1 && /^#/ { sub(/^# ?/, ""); print; next } NR > 1 { exit }' "$0"; }
