#!/usr/bin/env bash
# Puts a shop back to a backup set: stops the API and web, replaces the database and media, and for a set made by
# update.sh starts the images that ran before that update again (new code may not run on the old database).
#
# Usage: deploy/restore.sh [--env-file deploy/.env] [--yes] <set name>
#        deploy/restore.sh [--env-file deploy/.env] --list
set -euo pipefail
# shellcheck source=deploy/lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

shop="$deploy_dir/.env"
yes=false
list=false
set=""
while (($#)); do
    case $1 in
        --env-file)
            shop=${2:?--env-file needs a file}
            shift
            ;;
        --yes) yes=true ;;
        --list) list=true ;;
        -h | --help)
            usage
            exit 0
            ;;
        -*) die "unknown option $1" ;;
        *) set=$1 ;;
    esac
    shift
done
use_shop "$shop"

if $list; then
    compose run --rm -T backup sh /scripts/list.sh
    exit 0
fi
[[ $set =~ ^[0-9]{8}-[0-9]{6}-[a-z-]+$ ]] || die "name a backup set (deploy/restore.sh --list shows them)"
manifest=$(compose run --rm -T backup cat "/backups/$set/manifest.txt" | tr -d '\r') || die "no backup set $set"

if ! $yes; then
    echo "This replaces the database and media of $env_file with backup $set."
    read -r -p "Type the set name to go on: " answer
    [[ $answer == "$set" ]] || die "nothing was changed"
fi

say "stopping the API and web"
compose stop api web
compose run --rm -T backup sh /scripts/restore.sh --replace "$set"

# images=api=sha256:...;web=sha256:...; (only in sets made by update.sh)
images=$(sed -n 's/^images=//p' <<<"$manifest" | head -n 1)
IFS=';' read -r -a pairs <<<"$images"
for pair in "${pairs[@]}"; do
    [[ $pair == *=* ]] || continue
    service=${pair%%=*}
    id=${pair#*=}
    if docker image inspect "$id" >/dev/null 2>&1; then
        ref=$(service_image "$service")
        [[ -n $ref ]] || die "no image for $service in $compose_file"
        say "$service: back to the image of $set"
        docker image tag "$id" "$ref"
    else
        echo "WARNING: the $service image of $set is gone; the current one starts (it migrates the restored database)." >&2
    fi
done

compose up -d
say "waiting for the API"
wait_ready || die "the shop did not become ready; see: docker compose -f deploy/docker-compose.yml --env-file $env_file logs api"
say "restored $set"
