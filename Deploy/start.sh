#!/bin/bash
#
# Runs the installed agent. macOS starts this at boot, and again if it ever ends.
#
# A version that was just installed is on trial: the file "trying" names it, and the agent deletes that file once it has
# run properly for a few seconds. If it ends or takes too long before that, this goes back to the version before. It is
# separate from the agent so that a version that can't start can't stop this from working.
#
# Written for macOS's own bash, 3.2.
#
set -u
root="$(cd "$(dirname "$0")" && pwd)"
limit="${MODELR_TRIAL_SECONDS:-60}"
agent=""

say() { echo "$(date -u '+%Y-%m-%d %H:%M:%SZ') $*" >&2; }
read_file() { [ -f "$root/$1" ] && tr -d '[:space:]' < "$root/$1"; }
write_file() { printf '%s\n' "$2" > "$root/$1.new" && mv -f "$root/$1.new" "$root/$1"; }

start() {
    set -- "$root/versions/$1/modelr-agent" --data "$root/data" --install "$root" --port "$(read_file port || echo 5280)"
    [ -f "$root/releases" ] && set -- "$@" --releases "$(read_file releases)"
    "$@" &
    agent=$!
}

# Waits for the agent even if a signal interrupts the wait.
finish() {
    local code
    while :; do
        wait "$agent"; code=$?
        kill -0 "$agent" 2>/dev/null || return "$code"
    done
}

stop() {
    trap '' TERM INT
    [ -n "$agent" ] && kill -TERM "$agent" 2>/dev/null && finish
    exit 0
}
trap stop TERM INT

version="$(read_file current)" || { say "there is no current version in $root"; exit 1; }
start "$version"

if [ "$(read_file trying)" = "$version" ]; then
    waited=0
    while [ -f "$root/trying" ] && kill -0 "$agent" 2>/dev/null && [ "$waited" -lt "$limit" ]; do
        sleep 1
        waited=$((waited + 1))
    done
    if [ -f "$root/trying" ]; then
        previous="$(read_file previous)"
        if [ -z "$previous" ] || [ "$previous" = "$version" ] || [ ! -x "$root/versions/$previous/modelr-agent" ]; then
            say "version $version didn't start properly, and there is no version to go back to"
            kill -KILL "$agent" 2>/dev/null
            exit 1
        fi
        say "version $version didn't start properly within $waited seconds; going back to $previous"
        kill -KILL "$agent" 2>/dev/null
        finish 2>/dev/null
        write_file failed "$version"
        write_file current "$previous"
        rm -f "$root/trying"
        start "$previous"
    fi
fi

finish; code=$?
# 75 is the agent asking to be started again as a new version. This file may be new too, so start it afresh.
[ "$code" -eq 75 ] && exec /bin/bash "$root/start.sh"
say "the agent ended with code $code"
exit "$code"
