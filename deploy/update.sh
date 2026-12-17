#!/usr/bin/env bash
# Updates one shop or several, one after the other:
#   1. a backup set "...-pre-update" (database + media, verified by a test restore) that also records the running images,
#   2. the new images: "docker compose pull" (images from REGISTRY/IMAGE_TAG) or, with --build, built from this checkout,
#   3. "docker compose up -d": the API applies the new migrations on start,
#   4. waits until the API is ready (UPDATE_WAIT_SECONDS, default 300).
# When a shop does not come up, the script stops and prints the command that puts it back as it was.
#
# Usage: deploy/update.sh [--build] [env-file ...]        (default: deploy/.env)
#   For a newer version set IMAGE_TAG in the env file first (or "git pull" before --build).
set -euo pipefail
# shellcheck source=deploy/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

build=false
shops=()
for arg in "$@"; do
    case $arg in
        --build) build=true ;;
        -h | --help)
            usage
            exit 0
            ;;
        -*) die "unknown option $arg" ;;
        *) shops+=("$arg") ;;
    esac
done
((${#shops[@]})) || shops=("$deploy_dir/.env")

update_shop() {
    use_shop "$1"
    say "== $env_file: backup before the update"
    local images set
    images=$(running_images)
    set=$(backup_now pre-update "$images") || die "the backup failed; nothing was changed"
    say "backup $set"

    if $build; then
        say "building the images"
        compose build api web || failed "$set" "the build failed"
    else
        say "pulling the images"
        compose pull api web || failed "$set" "pulling the images failed"
    fi
    compose up -d --remove-orphans || failed "$set" "starting the new version failed"

    say "waiting for the API (it applies migrations on start)"
    wait_ready || failed "$set" "the API did not become ready"
    say "$env_file is up to date"
}

# Stops everything and says how to put the shop back as it was before this update.
failed() {
    echo "ERROR: $env_file: $2. To put the shop back as it was before this update:" >&2
    echo "  deploy/restore.sh --env-file $env_file $1" >&2
    echo "Logs: docker compose -f deploy/docker-compose.yml --env-file $env_file logs api" >&2
    exit 1
}

for shop in "${shops[@]}"; do
    update_shop "$shop"
done
