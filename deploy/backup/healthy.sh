#!/bin/sh
# The backup container's health: healthy while the last good backup is less than 26 hours old.
here=$(dirname "$0")
# shellcheck source=deploy/backup/common.sh
. "$here/common.sh"
recent_success || { echo "no good backup in the last 26 hours"; exit 1; }
